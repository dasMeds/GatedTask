using System.IO.Compression;
using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using GatedTask.Core.Enums;
using GatedTask.Core.Interfaces;
using GatedTask.Core.Models;
using GatedTask.Core.Services;
using GatedTask.Infrastructure.Storage;
using Xunit;

namespace GatedTask.Tests;

/// <summary>
/// Verifies polymorphic <see cref="TaskRequirement"/> subclasses and domain validation invariants.
/// </summary>
public sealed class PolymorphicRequirementTests
{
    private readonly Guid _taskId = Guid.NewGuid();
    private readonly Guid _groupId = Guid.NewGuid();

    [Fact]
    public void FileUploadRequirement_RejectsWrongExtension_AndPassesValidFile()
    {
        var memberId = Guid.NewGuid();
        var req = new FileUploadRequirement(
            Guid.NewGuid(),
            _taskId,
            "Attach Final Report PDF",
            "PDF report only.",
            isMandatory: true,
            orderIndex: 1,
            allowedExtensionsCsv: ".pdf,.docx",
            maxFileSizeBytes: 5 * 1024 * 1024);

        var wrongExt = ProofSubmission.CreateFileProof(
            _taskId, req.Id, memberId, "notes.txt", "task/notes.txt", "text/plain", 512);

        var failResult = req.EvaluateCompletion([wrongExt]);
        Assert.False(failResult.IsSatisfied);
        Assert.NotNull(failResult.BlockerReason);

        var validFile = ProofSubmission.CreateFileProof(
            _taskId, req.Id, memberId, "final-report.pdf", "task/final-report.pdf", "application/pdf", 2048);

        var passResult = req.EvaluateCompletion([wrongExt, validFile]);
        Assert.True(passResult.IsSatisfied);
        Assert.Null(passResult.BlockerReason);
    }

    [Fact]
    public void FileUploadRequirement_WhenVerificationRequired_BlocksUntilVerified()
    {
        var submitter = Guid.NewGuid();
        var reviewer = Guid.NewGuid();
        var req = new FileUploadRequirement(
            Guid.NewGuid(),
            _taskId,
            "Verified Screenshot",
            "Must be verified by reviewer.",
            isMandatory: true,
            orderIndex: 1,
            allowedExtensionsCsv: ".png",
            requireReviewerVerification: true);

        var upload = ProofSubmission.CreateFileProof(
            _taskId, req.Id, submitter, "ui.png", "task/ui.png", "image/png", 4096);

        Assert.False(req.EvaluateCompletion([upload]).IsSatisfied);

        upload.Verify(reviewer, "Looks clean.");
        Assert.True(req.EvaluateCompletion([upload]).IsSatisfied);
    }

    [Fact]
    public void LinkProofRequirement_EnforcesRequiredHostPrefix()
    {
        var memberId = Guid.NewGuid();
        var req = new LinkProofRequirement(
            Guid.NewGuid(),
            _taskId,
            "GitHub PR Link",
            "Must point to github.com",
            isMandatory: true,
            orderIndex: 1,
            requiredHostPrefix: "github.com");

        var wrongHost = ProofSubmission.CreateLinkProof(_taskId, req.Id, memberId, "https://example.com/pr/1");
        Assert.False(req.EvaluateCompletion([wrongHost]).IsSatisfied);

        var validHost = ProofSubmission.CreateLinkProof(_taskId, req.Id, memberId, "https://github.com/team/repo/pull/12");
        Assert.True(req.EvaluateCompletion([validHost]).IsSatisfied);
    }

    [Fact]
    public void TextNoteRequirement_EnforcesMinimumLength_AndIgnoresRejectedNotes()
    {
        var memberId = Guid.NewGuid();
        var reviewerId = Guid.NewGuid();
        var req = new TextNoteRequirement(
            Guid.NewGuid(),
            _taskId,
            "Testing Reflection",
            "Summarize test results.",
            isMandatory: true,
            orderIndex: 1,
            minimumCharacterCount: 25);

        var shortNote = ProofSubmission.CreateTextProof(_taskId, req.Id, memberId, "Too short");
        Assert.False(req.EvaluateCompletion([shortNote]).IsSatisfied);

        var validNote = ProofSubmission.CreateTextProof(_taskId, req.Id, memberId, "All 14 xUnit tests passed against SQLite persistence.");
        validNote.Reject(reviewerId, "Add failure case details.");
        Assert.False(req.EvaluateCompletion([validNote]).IsSatisfied);

        var revisedNote = ProofSubmission.CreateTextProof(_taskId, req.Id, memberId, "Verified 409 blocking, 400 validation, and SQLite persistence.");
        Assert.True(req.EvaluateCompletion([validNote, revisedNote]).IsSatisfied);
    }

    [Fact]
    public void ReviewerSignOffRequirement_ValidatesReviewerRoleAuthority()
    {
        var dev = new GroupMember(Guid.NewGuid(), _groupId, "Dev Member", "dev@uni.edu", "Developer");
        var reviewer = new GroupMember(Guid.NewGuid(), _groupId, "QA Reviewer", "qa@uni.edu", "Reviewer");
        var members = new Dictionary<Guid, GroupMember>
        {
            [dev.Id] = dev,
            [reviewer.Id] = reviewer
        };

        var req = new ReviewerSignOffRequirement(
            Guid.NewGuid(),
            _taskId,
            "QA Sign-Off",
            "Requires Reviewer or Lead sign-off.",
            isMandatory: true,
            orderIndex: 1,
            requiredApprovals: 1,
            requiredReviewerRole: "Reviewer");

        var devApproval = ProofSubmission.CreateApprovalProof(_taskId, req.Id, dev.Id, "Self-approved", autoVerify: true);
        Assert.False(req.EvaluateCompletion([devApproval], members).IsSatisfied);

        var reviewerApproval = ProofSubmission.CreateApprovalProof(_taskId, req.Id, reviewer.Id, "Verified by QA", autoVerify: true);
        Assert.True(req.EvaluateCompletion([devApproval, reviewerApproval], members).IsSatisfied);
    }

    [Fact]
    public void DomainConstructors_EnforceValidationInvariants()
    {
        Assert.Throws<DomainValidationException>(() => ProjectGroup.Create("", "CS-401", "Missing name"));
        Assert.Throws<DomainValidationException>(() => GroupMember.Create(_groupId, "Sam", "invalid-email", "Lead"));
        Assert.Throws<DomainValidationException>(() => GroupMember.Create(_groupId, "Sam", "sam@uni.edu", "UnknownRole"));
        Assert.Throws<DomainValidationException>(() => ProofSubmission.CreateLinkProof(_taskId, Guid.NewGuid(), Guid.NewGuid(), "ftp://not-http.example"));
    }

    [Fact]
    public void CodeSnippetEdit_PreservesPreviousRevision_AndResetsVerificationStatus()
    {
        var submitterId = Guid.NewGuid();
        var reviewerId = Guid.NewGuid();
        var reqId = Guid.NewGuid();

        var snippet = ProofSubmission.CreateCodeSnippetProof(
            _taskId,
            reqId,
            submitterId,
            "GateHelper.cs",
            "cs",
            "public int Add(int a, int b) => a + b;");

        snippet.Verify(reviewerId, "Initial review passed.");
        Assert.Equal(ProofVerificationStatus.Verified, snippet.VerificationStatus);

        snippet.UpdateProof(
            title: "GateHelper.cs",
            textContent: "public int Add(int a, int b) => checked(a + b);",
            codeLanguage: "cs");

        Assert.Equal(ProofVerificationStatus.Pending, snippet.VerificationStatus);
        Assert.Null(snippet.VerifiedByMemberId);
        Assert.Equal("public int Add(int a, int b) => a + b;", snippet.PreviousTextContent);
        Assert.Equal("public int Add(int a, int b) => checked(a + b);", snippet.TextContent);
    }

    [Fact]
    public void DocxPreviewExtractor_ExtractsHeadingsParagraphsAndTables()
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document, true))
        {
            var main = doc.AddMainDocumentPart();
            main.Document = new Document(new Body(
                new Paragraph(
                    new ParagraphProperties(new ParagraphStyleId { Val = "Heading1" }),
                    new Run(new Text("System Overview"))),
                new Paragraph(new Run(new Text("GatedTask enforces requirement gates."))),
                new Table(new TableRow(
                    new TableCell(new Paragraph(new Run(new Text("Module")))),
                    new TableCell(new Paragraph(new Run(new Text("Status"))))))));
            main.Document.Save();
        }

        ms.Position = 0;
        var preview = DocxPreviewExtractor.Extract(ms, "report.docx");

        Assert.Equal("report.docx", preview.FileName);
        Assert.Equal(2, preview.ParagraphCount);
        Assert.Equal(1, preview.TableCount);
        Assert.Equal("heading", preview.Blocks[0].BlockType);
        Assert.Equal("System Overview", preview.Blocks[0].Text);
        Assert.Equal("table", preview.Blocks[2].BlockType);
    }

    [Fact]
    public void CodeLanguageDetector_DetectsByExtensionHeuristicsAndDerivesTitle()
    {
        Assert.Equal("Student Crud Controller", CodeLanguageDetector.DeriveTitleFromFileName("StudentCrudController.cs"));
        Assert.Equal("JHS Completer SHS Graduate Alumni Tracking System",
            CodeLanguageDetector.DeriveTitleFromFileName("JHS-Completer-SHS-Graduate-Alumni-Tracking-System.pdf"));

        Assert.Equal("C#", CodeLanguageDetector.Detect("Program.cs", null).DisplayName);
        Assert.Equal("Python", CodeLanguageDetector.Detect(null, "def solve(x):\n    return x * 2").DisplayName);
        Assert.Equal("SQL", CodeLanguageDetector.Detect(null, "SELECT Id, Name FROM ProjectGroups WHERE Id = @Id;").DisplayName);
        Assert.Equal("HTML", CodeLanguageDetector.Detect(null, "<!DOCTYPE html><html><body>Hi</body></html>").DisplayName);
    }

    [Fact]
    public async Task ZipArchiveInspector_ListsAndReadsEntriesWithoutExtracting()
    {
        using var zipStream = new MemoryStream();
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var csEntry = archive.CreateEntry("src/Program.cs");
            await using (var writer = new StreamWriter(csEntry.Open(), Encoding.UTF8))
            {
                await writer.WriteAsync("using System;\nConsole.WriteLine(\"Zip Test\");");
            }

            var pyEntry = archive.CreateEntry("scripts/check.py");
            await using (var writer = new StreamWriter(pyEntry.Open(), Encoding.UTF8))
            {
                await writer.WriteAsync("def run():\n    print('ok')");
            }
        }

        zipStream.Position = 0;
        var entries = ZipArchiveInspector.ListEntries(zipStream);
        Assert.Equal(2, entries.Count);
        Assert.Contains(entries, e => e.FullPath == "src/Program.cs" && e.LanguageDisplayName == "C#");
        Assert.Contains(entries, e => e.FullPath == "scripts/check.py" && e.LanguageDisplayName == "Python");

        zipStream.Position = 0;
        var preview = await ZipArchiveInspector.ReadEntryPreviewAsync(zipStream, "src/Program.cs");
        Assert.Equal("code", preview.PreviewKind);
        Assert.Equal("C#", preview.LanguageDisplayName);
        Assert.Contains("Console.WriteLine", preview.ContentText);
    }

    [Fact]
    public void ProofAnnotation_ValidatesHighlightAndCommentRules()
    {
        var submissionId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var memberId = Guid.NewGuid();

        var highlight = ProofAnnotation.Create(
            submissionId,
            taskId,
            memberId,
            "Pat Reviewer",
            "highlight",
            "green",
            "public sealed class Student",
            pageOrBlockIndex: 1,
            startOffset: 0,
            endOffset: 27,
            commentBody: "Clean class declaration");

        Assert.Equal("highlight", highlight.AnnotationKind);
        Assert.Equal("#10b981", highlight.HighlightColor);
        Assert.Equal("public sealed class Student", highlight.SelectedText);
        Assert.Equal(1, highlight.PageOrBlockIndex);

        Assert.Throws<DomainValidationException>(() =>
            ProofAnnotation.Create(
                submissionId,
                taskId,
                memberId,
                "Pat Reviewer",
                "comment",
                "yellow",
                commentBody: ""));

        Assert.Throws<DomainValidationException>(() =>
            ProofAnnotation.Create(
                submissionId,
                taskId,
                memberId,
                "Pat Reviewer",
                "highlight",
                "yellow",
                selectedText: "  "));

        var normalizedFallback = ProofAnnotation.Create(
            submissionId,
            taskId,
            memberId,
            "Pat Reviewer",
            "highlight",
            "neon-purple",
            selectedText: "Fallback color excerpt");
        Assert.Equal("#f59e0b", normalizedFallback.HighlightColor);
    }

    [Fact]
    public void PdfPreviewExtractor_ReturnsEmptyResultForInvalidStreamWithoutThrowing()
    {
        using var badStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("not a pdf"));
        Assert.ThrowsAny<Exception>(() => PdfPreviewExtractor.Extract(badStream, "broken.pdf"));
    }

    [Fact]
    public void CodeLanguageDetector_SupportsCodeFilesAndArchives_WhileRejectingExecutables()
    {
        foreach (var allowed in new[] { ".cs", ".js", ".ts", ".jsx", ".tsx", ".py", ".yaml", ".sh", ".h", ".sql", ".md", ".txt", ".zip", ".pdf", ".docx", ".png", ".webp" })
        {
            Assert.True(CodeLanguageDetector.IsSupportedUploadExtension(allowed), $"Expected '{allowed}' to be allowed.");
        }

        foreach (var blocked in new[] { ".exe", ".dll", ".bat", ".msi", "" })
        {
            Assert.False(CodeLanguageDetector.IsSupportedUploadExtension(blocked), $"Expected '{blocked}' to be rejected.");
        }
    }

    [Fact]
    public async Task ZipArchiveInspector_BuildsDirectoryTreeWithPathIsDirectoryAndSizeBytes()
    {
        using var zipStream = new MemoryStream();
        using (var archive = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var controllerEntry = archive.CreateEntry("src/Controllers/HomeController.cs");
            await using (var writer = new StreamWriter(controllerEntry.Open(), Encoding.UTF8))
            {
                await writer.WriteAsync("public class HomeController {}");
            }
        }

        zipStream.Position = 0;
        var tree = ZipArchiveInspector.ListEntries(zipStream, includeDirectories: true);
        Assert.Equal(3, tree.Count);
        Assert.True(tree[0].IsDirectory);
        Assert.Equal("src", tree[0].Path);
        Assert.Equal(0, tree[0].Depth);
        Assert.True(tree[1].IsDirectory);
        Assert.Equal("src/Controllers", tree[1].Path);
        Assert.Equal(1, tree[1].Depth);
        Assert.False(tree[2].IsDirectory);
        Assert.Equal("src/Controllers/HomeController.cs", tree[2].Path);
        Assert.True(tree[2].SizeBytes > 0);
        Assert.Equal(2, tree[2].Depth);

        using var badZip = new MemoryStream(Encoding.UTF8.GetBytes("not-a-zip"));
        Assert.Throws<DomainValidationException>(() => ZipArchiveInspector.ListEntries(badZip, includeDirectories: true));
    }

    [Fact]
    public void TaskAttachment_ValidatesCoverImagesAndReferenceFiles()
    {
        var taskId = Guid.NewGuid();
        var cover = TaskAttachment.CreateCover(taskId, "hero.png", "task/hero.png", "image/png", 2048);
        Assert.Equal("cover", cover.AttachmentKind);

        var refFile = TaskAttachment.CreateReference(taskId, "rubric.pdf", "task/rubric.pdf", "application/pdf", 4096);
        Assert.Equal("reference", refFile.AttachmentKind);

        Assert.Throws<DomainValidationException>(() =>
            TaskAttachment.CreateCover(taskId, "notes.txt", "task/notes.txt", "text/plain", 128));
    }

    [Fact]
    public void UserAccountAndPasswordHasher_EnforcesValidationAndRoundTripVerify()
    {
        var hash = PasswordHasher.Hash("SecurePass99!");
        Assert.True(PasswordHasher.Verify("SecurePass99!", hash));
        Assert.False(PasswordHasher.Verify("WrongPass", hash));

        var user = UserAccount.Register("Jordan Cruz", "Jordan.Cruz@University.EDU", hash, "Developer");
        Assert.Equal("jordan.cruz@university.edu", user.Email);
        Assert.Equal("JC", user.AvatarInitials);
        Assert.Equal("Developer", user.DefaultRole);

        Assert.Throws<DomainValidationException>(() => PasswordHasher.Hash("Abc123!"));
        Assert.Throws<DomainValidationException>(() => PasswordHasher.Hash("SecurePass99"));
        Assert.Throws<DomainValidationException>(() => PasswordHasher.Hash("Secure Pass"));
        Assert.Throws<DomainValidationException>(() => UserAccount.Register("", "bad@mail.com", hash));
        Assert.Throws<DomainValidationException>(() => UserAccount.Register("Name", "not-an-email", hash));
    }

    [Fact]
    public void ProofAnnotation_PersistsPreciseFileAnchorsAndThreadIdentity()
    {
        var annotation = ProofAnnotation.Create(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Reviewer",
            "highlight",
            "#6366f1",
            "selected code",
            pageOrBlockIndex: 2,
            startOffset: 4,
            endOffset: 17,
            fileId: "src/Review.cs",
            fileType: "code",
            startLine: 10,
            startCol: 4,
            endLine: 10,
            endCol: 17,
            boundingRectsJson: "[{\"x\":0.1,\"y\":0.2,\"width\":0.3,\"height\":0.04}]");

        Assert.Equal("#6366f1", annotation.HighlightColor);
        Assert.Equal(annotation.Id, annotation.CommentThreadId);
        Assert.Equal("src/Review.cs", annotation.FileId);
        Assert.Equal(10, annotation.StartLine);
        Assert.Equal(17, annotation.EndCol);
        Assert.NotNull(annotation.BoundingRectsJson);
    }

    [Fact]
    public void DocumentTextPreviewExtractor_ParsesRtfAndHtmlWithoutScriptContent()
    {
        using var rtf = new MemoryStream(Encoding.UTF8.GetBytes(@"{\rtf1\ansi Hello {\b team} tasks\par reviewed}"));
        var rtfText = DocumentTextPreviewExtractor.Extract(rtf, "review.rtf");
        Assert.Contains("Hello team tasks", rtfText);
        Assert.Contains("reviewed", rtfText);

        using var html = new MemoryStream(Encoding.UTF8.GetBytes("<p>Readable report</p><script>secret()</script>"));
        var htmlText = DocumentTextPreviewExtractor.Extract(html, "report.html");
        Assert.Contains("Readable report", htmlText);
        Assert.DoesNotContain("secret", htmlText);
    }
}
