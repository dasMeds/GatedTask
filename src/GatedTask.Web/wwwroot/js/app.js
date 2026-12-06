/* GatedTask Workspace Controller: multi-source proofs, in-app inspection + diffs, and Light/Dark themes */
(() => {
  "use strict";

  const THEME_STORAGE_KEY = "gatedtask.theme";
  const SUPPORTED_NOTIFICATION_LEADS = [1, 12, 24, 48];
  const DEFAULT_NOTIFICATION_LEADS = [24, 12, 1];
  const TUTORIAL_STEPS = [
    { selector: "#spacesView .space-directory-card", view: "spaces", title: "Choose a project space", body: "Each space keeps its team, tasks, deadlines, and proof together." },
    { selector: "#btnNewTask", view: "workspace", title: "Create clear tasks", body: "Give work an owner, deadline, and requirements before proof is submitted." },
    { selector: ".proof-entry-actions [data-inspect-sub]", fallbackSelector: "#checklistList", view: "workspace", prepareProofReview: true, title: "Review proof side by side", body: "Open Verify to compare a submission, highlight exact text, and keep comments attached." },
    { selector: "#navCalendar", view: "calendar", title: "Plan the timeline", body: "Jump to any month or date and see tasks on their due days." },
    { selector: "#btnNotifications", view: "workspace", title: "Stay ahead of deadlines", body: "The bell collects deadline, review-comment, and verification alerts." },
    { selector: "#btnAccountMenu", view: "workspace", title: "Manage your account", body: "Open this menu for Settings, security, preferences, and sign out." }
  ];
  const HIGHLIGHT_PALETTE = [
    { name: "Amber", hex: "#f59e0b" },
    { name: "Emerald", hex: "#10b981" },
    { name: "Sky Blue", hex: "#0ea5e9" },
    { name: "Rose", hex: "#f43f5e" },
    { name: "Violet", hex: "#8b5cf6" },
    { name: "Teal", hex: "#14b8a6" },
    { name: "Coral", hex: "#f97316" },
    { name: "Indigo", hex: "#6366f1" }
  ];

  const LABEL_MAP = {
    Open: "Open",
    InProgress: "In Progress",
    SubmittedForReview: "In Review",
    ChangesRequested: "Changes Requested",
    Completed: "Completed",

    File: "File",
    Link: "Link",
    CodeSnippet: "Code",
    TextNote: "Note",
    Approval: "Sign-off",

    Pending: "Pending Review",
    Verified: "Verified",
    Rejected: "Changes Needed"
  };

  const TIMELINE_VERB_MAP = {
    GroupCreated: "created space",
    MemberAdded: "added member",
    TaskCreated: "opened task",
    TaskUpdated: "updated task",
    StatusChanged: "changed stage",
    RequirementAdded: "added requirement",
    RequirementRemoved: "removed requirement",
    ProofSubmitted: "attached proof",
    ProofEdited: "edited proof",
    ProofVerified: "verified proof",
    ProofRejected: "requested changes",
    CompletionBlocked: "completion blocked",
    TaskCompleted: "completed task",
    ProofCommented: "commented on proof"
  };

  const nowDate = new Date();
  const state = {
    currentUser: null,
    groups: [],
    selectedGroupId: null,
    selectedActorId: null,
    statusFilter: "",
    allGroupTasks: [],
    tasks: [],
    selectedTask: null,
    activeNav: "workspace",
    calendarYear: nowDate.getUTCFullYear(),
    calendarMonth: nowDate.getUTCMonth(),
    calendarStatusFilter: "",
    activityFilter: "all",
    notifications: [],
    commentEventIds: [],
    commentNotificationsInitialized: false,
    notificationTimer: null,
    tutorialCleanup: null
  };

  const el = {
    authScreen: document.getElementById("authScreen"),
    btnAuthThemeToggle: document.getElementById("btnAuthThemeToggle"),
    tabAuthLogin: document.getElementById("tabAuthLogin"),
    tabAuthRegister: document.getElementById("tabAuthRegister"),
    authErrorBanner: document.getElementById("authErrorBanner"),
    loginForm: document.getElementById("loginForm"),
    loginEmail: document.getElementById("loginEmail"),
    loginPassword: document.getElementById("loginPassword"),
    btnFillDemoLogin: document.getElementById("btnFillDemoLogin"),
    registerForm: document.getElementById("registerForm"),
    registerPassword: document.getElementById("registerPassword"),
    registerConfirmPassword: document.getElementById("registerConfirmPassword"),
    registerPasswordChecklist: document.getElementById("registerPasswordChecklist"),
    registerConfirmFeedback: document.getElementById("registerConfirmFeedback"),
    appShell: document.querySelector(".app-shell"),
    userBadgeAvatar: document.getElementById("userBadgeAvatar"),
    userBadgeName: document.getElementById("userBadgeName"),
    accountMenu: document.getElementById("accountMenu"),
    btnAccountMenu: document.getElementById("btnAccountMenu"),
    accountDropdown: document.getElementById("accountDropdown"),
    btnLogout: document.getElementById("btnLogout"),
    navWorkspace: document.getElementById("navWorkspace"),
    navCalendar: document.getElementById("navCalendar"),
    navSpaces: document.getElementById("navSpaces"),
    workspaceView: document.getElementById("workspaceView"),
    calendarView: document.getElementById("calendarView"),
    spacesView: document.getElementById("spacesView"),
    btnThemeToggle: document.getElementById("btnThemeToggle"),
    themeIcon: document.getElementById("themeIcon"),
    themeLabel: document.getElementById("themeLabel"),
    btnNotifications: document.getElementById("btnNotifications"),
    notificationUnreadBadge: document.getElementById("notificationUnreadBadge"),
    notificationsMenu: document.getElementById("notificationsMenu"),
    notificationList: document.getElementById("notificationList"),
    btnMarkNotificationsRead: document.getElementById("btnMarkNotificationsRead"),
    btnSettings: document.getElementById("btnSettings"),
    spaceSwitcher: document.getElementById("spaceSwitcher"),
    spaceSwitcherBtn: document.getElementById("spaceSwitcherBtn"),
    spaceSwitcherAvatar: document.getElementById("spaceSwitcherAvatar"),
    spaceSwitcherCode: document.getElementById("spaceSwitcherCode"),
    spaceSwitcherName: document.getElementById("spaceSwitcherName"),
    spaceSwitcherCount: document.getElementById("spaceSwitcherCount"),
    spaceSwitcherMenu: document.getElementById("spaceSwitcherMenu"),
    spaceSearchInput: document.getElementById("spaceSearchInput"),
    spaceSwitcherList: document.getElementById("spaceSwitcherList"),
    groupCourseBadge: document.getElementById("groupCourseBadge"),
    groupTitle: document.getElementById("groupTitle"),
    groupSlug: document.getElementById("groupSlug"),
    groupDescription: document.getElementById("groupDescription"),
    groupChartSummary: document.getElementById("groupChartSummary"),
    groupStatusChart: document.getElementById("groupStatusChart"),
    groupChartLegend: document.getElementById("groupChartLegend"),
    memberList: document.getElementById("memberList"),
    btnAddMember: document.getElementById("btnAddMember"),
    taskCountBadge: document.getElementById("taskCountBadge"),
    statusFilterBar: document.getElementById("statusFilterBar"),
    taskList: document.getElementById("taskList"),
    emptyDetailState: document.getElementById("emptyDetailState"),
    activeTaskContainer: document.getElementById("activeTaskContainer"),
    taskCoverImg: document.getElementById("taskCoverImg"),
    btnInspectCover: document.getElementById("btnInspectCover"),
    detailTaskNumber: document.getElementById("detailTaskNumber"),
    detailStatusBadge: document.getElementById("detailStatusBadge"),
    detailPriorityBadge: document.getElementById("detailPriorityBadge"),
    detailAssignee: document.getElementById("detailAssignee"),
    detailDueDate: document.getElementById("detailDueDate"),
    detailTaskTitle: document.getElementById("detailTaskTitle"),
    detailTaskDescription: document.getElementById("detailTaskDescription"),
    taskReferenceStrip: document.getElementById("taskReferenceStrip"),
    taskReferenceList: document.getElementById("taskReferenceList"),
    taskStatusSelect: document.getElementById("taskStatusSelect"),
    btnMarkCompleted: document.getElementById("btnMarkCompleted"),
    gateBanner: document.getElementById("gateBanner"),
    gateBannerTitle: document.getElementById("gateBannerTitle"),
    gateCountSummary: document.getElementById("gateCountSummary"),
    gateBannerSubtitle: document.getElementById("gateBannerSubtitle"),
    blockerAlert: document.getElementById("blockerAlert"),
    blockerAlertSummary: document.getElementById("blockerAlertSummary"),
    blockerAlertList: document.getElementById("blockerAlertList"),
    checklistList: document.getElementById("checklistList"),
    activityCountBadge: document.getElementById("activityCountBadge"),
    activityFilterBar: document.getElementById("activityFilterBar"),
    timelineList: document.getElementById("timelineList"),
    timelineNoteForm: document.getElementById("timelineNoteForm"),
    timelineNoteInput: document.getElementById("timelineNoteInput"),
    btnCalPrev: document.getElementById("btnCalPrev"),
    btnCalToday: document.getElementById("btnCalToday"),
    btnCalNext: document.getElementById("btnCalNext"),
    calMonthTitle: document.getElementById("calMonthTitle"),
    calMonthSelect: document.getElementById("calMonthSelect"),
    calYearSelect: document.getElementById("calYearSelect"),
    calendarDateJump: document.getElementById("calendarDateJump"),
    btnCalendarDateJump: document.getElementById("btnCalendarDateJump"),
    calendarWeekdays: document.getElementById("calendarWeekdays"),
    calStatusFilterBar: document.getElementById("calStatusFilterBar"),
    calendarGrid: document.getElementById("calendarGrid"),
    unscheduledCountBadge: document.getElementById("unscheduledCountBadge"),
    unscheduledTaskList: document.getElementById("unscheduledTaskList"),
    spacesDirectoryGrid: document.getElementById("spacesDirectoryGrid"),
    btnSpacesViewNew: document.getElementById("btnSpacesViewNew"),
    toastBanner: document.getElementById("toastBanner"),
    modalBackdrop: document.getElementById("modalBackdrop"),
    modalDialog: document.querySelector(".modal-dialog"),
    modalTitle: document.getElementById("modalTitle"),
    modalBody: document.getElementById("modalBody"),
    threadDrawerBackdrop: document.getElementById("threadDrawerBackdrop"),
    threadDrawerTitle: document.getElementById("threadDrawerTitle"),
    threadDrawerSubtitle: document.getElementById("threadDrawerSubtitle"),
    threadDrawerBody: document.getElementById("threadDrawerBody"),
    btnCloseThreadDrawer: document.getElementById("btnCloseThreadDrawer"),
    inlinePreviewBackdrop: document.getElementById("inlinePreviewBackdrop"),
    inlinePreviewTitle: document.getElementById("inlinePreviewTitle"),
    inlinePreviewBody: document.getElementById("inlinePreviewBody"),
    btnCloseInlinePreview: document.getElementById("btnCloseInlinePreview")
  };

  // --- MS Teams-Style Space Tile Palette & Theme Persistence ---

  const SPACE_TILE_COLORS = [
    "#2563eb",
    "#0d9488",
    "#7c3aed",
    "#db2777",
    "#d97706",
    "#0284c7"
  ];

  function resolveSpaceThumbnailUrl(group) {
    return group?.thumbnailUrl || group?.backgroundUrl || null;
  }

  function resolveSpaceTileColor(group) {
    const seed = String(group?.courseCode || group?.name || "SP");
    let hash = 0;
    for (let i = 0; i < seed.length; i++) {
      hash = (hash * 31 + seed.charCodeAt(i)) >>> 0;
    }
    return SPACE_TILE_COLORS[hash % SPACE_TILE_COLORS.length];
  }

  function applyTheme(theme) {
    const normalized = theme === "dark" ? "dark" : "light";
    document.documentElement.setAttribute("data-theme", normalized);
    localStorage.setItem(THEME_STORAGE_KEY, normalized);
    if (state.currentUser) saveUserPreferences({ appearance: normalized });

    if (normalized === "dark") {
      el.themeIcon.innerHTML = `<svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="4" fill="none" stroke="currentColor" stroke-width="1.8"/><path d="M12 2v2m0 16v2M4.93 4.93l1.42 1.42m11.3 11.3 1.42 1.42M2 12h2m16 0h2M4.93 19.07l1.42-1.42m11.3-11.3 1.42-1.42" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round"/></svg>`;
      el.themeLabel.textContent = "Light";
      el.btnThemeToggle.setAttribute("title", "Switch to Light mode");
    } else {
      el.themeIcon.innerHTML = `<svg viewBox="0 0 24 24" aria-hidden="true"><path d="M20.5 15.2A8.5 8.5 0 0 1 8.8 3.5 8.8 8.8 0 1 0 20.5 15.2Z" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
      el.themeLabel.textContent = "Dark";
      el.btnThemeToggle.setAttribute("title", "Switch to Dark mode");
    }
    const settingsTheme = el.modalBody.querySelector("#settingsTheme");
    if (settingsTheme) settingsTheme.value = normalized;
  }

  function applyDensity(density) {
    document.documentElement.dataset.density = density === "compact" ? "compact" : "comfortable";
  }

  function getUserPreferences() {
    const userId = state.currentUser?.id;
    const defaults = {
      deadlineLeads: DEFAULT_NOTIFICATION_LEADS.slice(),
      notifyComments: true,
      notifyVerifications: true,
      density: "comfortable",
      dateFormat: "YYYY-MM-DD",
      weekStartsOn: "sunday",
      defaultView: "workspace"
    };
    if (!userId) return defaults;
    try {
      const saved = JSON.parse(localStorage.getItem(`gatedtask.preferences.${userId}`) || "{}");
      const deadlineLeads = Array.isArray(saved.deadlineLeads)
        ? saved.deadlineLeads.filter((hours) => SUPPORTED_NOTIFICATION_LEADS.includes(Number(hours))).map(Number)
        : DEFAULT_NOTIFICATION_LEADS.slice();
      return { ...defaults, ...saved, deadlineLeads };
    } catch {
      return defaults;
    }
  }

  function saveUserPreferences(updates) {
    if (!state.currentUser) return getUserPreferences();
    const preferences = { ...getUserPreferences(), ...updates };
    localStorage.setItem(`gatedtask.preferences.${state.currentUser.id}`, JSON.stringify(preferences));
    return preferences;
  }

  function getNotificationStorageKey() {
    return state.currentUser ? `gatedtask.notifications.${state.currentUser.id}` : null;
  }

  function saveNotifications() {
    const key = getNotificationStorageKey();
    if (key) {
      localStorage.setItem(key, JSON.stringify(state.notifications.slice(0, 60)));
    }
  }

  function renderNotifications() {
    const unreadCount = state.notifications.filter((item) => !item.read).length;
    el.notificationUnreadBadge.textContent = unreadCount > 99 ? "99+" : String(unreadCount);
    el.notificationUnreadBadge.classList.toggle("hidden", unreadCount === 0);
    el.notificationList.innerHTML = state.notifications.length
      ? state.notifications.map((item) => `
          <button type="button" class="notification-item ${item.read ? "" : "is-unread"}" data-notification-id="${escapeHtml(item.id)}">
            <strong>${escapeHtml(item.title)}</strong>
            <span>${escapeHtml(item.body)}</span>
            <small>${escapeHtml(formatDateTime(item.createdAtUtc))}</small>
          </button>
        `).join("")
      : `<p class="muted-text notification-empty">No notifications yet.</p>`;

    el.notificationList.querySelectorAll("[data-notification-id]").forEach((button) => {
      button.addEventListener("click", async () => {
        const notification = state.notifications.find((item) => item.id === button.dataset.notificationId);
        if (!notification) return;
        notification.read = true;
        saveNotifications();
        renderNotifications();
        el.notificationsMenu.classList.add("hidden");
        el.btnNotifications.setAttribute("aria-expanded", "false");

        try {
          await loadTaskDetail(notification.taskId);
          switchNavView("workspace");
          if (notification.submissionId) {
            const task = state.selectedTask;
            const submission = task?.proofSubmissions?.find((item) => item.id === notification.submissionId);
            if (task && submission) await openInspectProofModal(task, submission);
          }
        } catch (error) {
          showToast(error.message, "error");
        }
      });
    });
  }

  function addNotification(notification) {
    if (state.notifications.some((item) => item.id === notification.id)) return;
    state.notifications.unshift({ ...notification, read: false });
    state.notifications = state.notifications.slice(0, 60);
    saveNotifications();
  }

  function refreshDeadlineNotifications() {
    const now = Date.now();
    const leads = getUserPreferences().deadlineLeads;
    state.allGroupTasks.forEach((task) => {
      if (!task.dueDateUtc || task.status === "Completed") return;
      const dueAt = new Date(task.dueDateUtc).getTime();
      const remaining = dueAt - now;
      if (remaining <= 0) {
        addNotification({
          id: `deadline:${task.id}:overdue`,
          kind: "deadline",
          title: "Task overdue",
          body: `#${task.taskNumber} ${task.title} is overdue.`,
          taskId: task.id,
          createdAtUtc: new Date().toISOString()
        });
        return;
      }
      leads.forEach((hours) => {
        if (remaining <= hours * 60 * 60 * 1000) {
          addNotification({
            id: `deadline:${task.id}:${hours}`,
            kind: "deadline",
            title: "Deadline approaching",
            body: `#${task.taskNumber} ${task.title} is due within ${hours} hour${hours === 1 ? "" : "s"}.`,
            taskId: task.id,
            createdAtUtc: new Date().toISOString()
          });
        }
      });
    });
  }

  async function refreshCommentNotifications() {
    const preferences = getUserPreferences();
    const tasks = state.allGroupTasks.slice(0, 100);
    const timelines = await Promise.all(tasks.map(async (task) => ({
      task,
      events: await apiRequest(`/api/tasks/${task.id}/timeline`)
    })));
    const found = [];
    timelines.forEach(({ task, events }) => {
      (events || []).filter((event) =>
        ["ProofCommented", "ProofVerified", "ProofRejected"].includes(event.eventType) &&
        event.actorName !== state.currentUser?.fullName
      ).forEach((event) => found.push({ task, event }));
    });

    const storedIds = state.commentEventIds;
    if (!state.commentNotificationsInitialized) {
      state.commentEventIds = Array.from(new Set([...storedIds, ...found.map(({ event }) => event.id)])).slice(-300);
      state.commentNotificationsInitialized = true;
    } else {
      found.forEach(({ task, event }) => {
        if (state.commentEventIds.includes(event.id)) return;
        state.commentEventIds.push(event.id);
        const isComment = event.eventType === "ProofCommented";
        if ((isComment && !preferences.notifyComments) || (!isComment && !preferences.notifyVerifications)) return;
        let metadata = {};
        try {
          metadata = JSON.parse(event.metadataJson || "{}");
        } catch (error) {
          console.warn("Ignoring malformed proof-comment notification metadata.", error);
        }
        addNotification({
          id: `comment:${event.id}`,
          kind: isComment ? "comment" : "verification",
          title: isComment
            ? "New review comment"
            : event.eventType === "ProofVerified" ? "Proof verified" : "Changes requested",
          body: isComment
            ? `A teammate commented on #${task.taskNumber} ${task.title}.`
            : `A teammate updated the proof for #${task.taskNumber} ${task.title}.`,
          taskId: task.id,
          submissionId: metadata.submissionId || null,
          createdAtUtc: event.createdAtUtc
        });
      });
      state.commentEventIds = Array.from(new Set(state.commentEventIds)).slice(-300);
    }
    const key = `gatedtask.commentEvents.${state.currentUser?.id}`;
    if (state.currentUser) localStorage.setItem(key, JSON.stringify(state.commentEventIds));
  }

  async function refreshNotifications() {
    if (!state.currentUser) return;
    refreshDeadlineNotifications();
    try {
      await refreshCommentNotifications();
    } catch (error) {
      console.error("Could not refresh review-comment notifications.", error);
    }
    renderNotifications();
  }

  function startNotificationPolling() {
    if (state.notificationTimer) clearInterval(state.notificationTimer);
    const key = getNotificationStorageKey();
    try {
      state.notifications = key ? JSON.parse(localStorage.getItem(key) || "[]") : [];
      const eventsKey = `gatedtask.commentEvents.${state.currentUser?.id}`;
      state.commentEventIds = JSON.parse(localStorage.getItem(eventsKey) || "[]");
      if (!Array.isArray(state.notifications)) state.notifications = [];
      if (!Array.isArray(state.commentEventIds)) state.commentEventIds = [];
    } catch (error) {
      console.warn("Saved notification data could not be loaded.", error);
      state.notifications = [];
      state.commentEventIds = [];
    }
    state.commentNotificationsInitialized = false;
    refreshNotifications();
    state.notificationTimer = setInterval(refreshNotifications, 60_000);
  }

  function initTheme() {
    const saved = localStorage.getItem(THEME_STORAGE_KEY);
    if (saved === "light" || saved === "dark") {
      applyTheme(saved);
      return;
    }

    const prefersDark = window.matchMedia && window.matchMedia("(prefers-color-scheme: dark)").matches;
    applyTheme(prefersDark ? "dark" : "light");
  }

  // --- Formatting, Platform Detection & Code Diff Helpers ---

  function formatLabel(value) {
    if (!value) return "";
    if (Object.prototype.hasOwnProperty.call(LABEL_MAP, value)) {
      return LABEL_MAP[value];
    }
    return String(value).replace(/([a-z])([A-Z])/g, "$1 $2");
  }

  function formatTimelineVerb(eventType) {
    if (Object.prototype.hasOwnProperty.call(TIMELINE_VERB_MAP, eventType)) {
      return TIMELINE_VERB_MAP[eventType];
    }
    return formatLabel(eventType).toLowerCase();
  }

  /** Formats raw byte counts into readable KB / MB labels (e.g., 213228 -> "208 KB"). */
  function formatBytes(bytes) {
    if (bytes === null || bytes === undefined || Number.isNaN(Number(bytes))) return "";
    const n = Number(bytes);
    if (n < 1024) return `${n} B`;
    if (n < 1024 * 1024) return `${Math.round(n / 1024)} KB`;
    return `${(n / (1024 * 1024)).toFixed(1)} MB`;
  }

  function normalizeDateInput(value) {
    const raw = String(value ?? "").trim();
    if (!raw) return "";
    let year;
    let month;
    let day;
    let match = /^(\d{4})-(\d{1,2})-(\d{1,2})$/.exec(raw);
    if (match) {
      year = Number(match[1]);
      month = Number(match[2]);
      day = Number(match[3]);
    } else {
      match = /^(\d{1,2})\/(\d{1,2})\/(\d{4})$/.exec(raw);
      if (!match) return null;
      month = Number(match[1]);
      day = Number(match[2]);
      year = Number(match[3]);
    }

    const date = new Date(Date.UTC(year, month - 1, day));
    if (date.getUTCFullYear() !== year || date.getUTCMonth() !== month - 1 || date.getUTCDate() !== day) {
      return null;
    }
    return `${year}-${String(month).padStart(2, "0")}-${String(day).padStart(2, "0")}`;
  }

  function selectYearOption(select, year) {
    const value = String(year);
    if (!Array.from(select.options).some((option) => option.value === value)) {
      const option = document.createElement("option");
      option.value = value;
      option.textContent = value;
      const nextOption = Array.from(select.options).find((candidate) => Number(candidate.value) > year);
      select.insertBefore(option, nextOption || null);
    }
    select.value = value;
  }

  function formatDateInputForUser(value) {
    const isoDate = normalizeDateInput(value);
    if (!isoDate || getUserPreferences().dateFormat !== "MM/DD/YYYY") return isoDate;
    const [year, month, day] = isoDate.split("-");
    return `${month}/${day}/${year}`;
  }

  function updateDateFormatInputs() {
    const format = getUserPreferences().dateFormat;
    const placeholder = format === "MM/DD/YYYY"
      ? "MM/DD/YYYY or YYYY-MM-DD"
      : "YYYY-MM-DD or MM/DD/YYYY";
    if (el.calendarDateJump) el.calendarDateJump.placeholder = placeholder;
    document.querySelectorAll('[name="dueDateUtc"]').forEach((input) => {
      input.placeholder = placeholder;
    });
  }

  const LANG_EXT_MAP = {
    ".cs": { key: "cs", label: "C#" },
    ".js": { key: "js", label: "JavaScript" },
    ".ts": { key: "ts", label: "TypeScript" },
    ".jsx": { key: "jsx", label: "JSX" },
    ".tsx": { key: "tsx", label: "TSX" },
    ".html": { key: "html", label: "HTML" },
    ".htm": { key: "html", label: "HTML" },
    ".css": { key: "css", label: "CSS" },
    ".py": { key: "py", label: "Python" },
    ".java": { key: "java", label: "Java" },
    ".cpp": { key: "cpp", label: "C++" },
    ".cc": { key: "cpp", label: "C++" },
    ".cxx": { key: "cpp", label: "C++" },
    ".c": { key: "c", label: "C" },
    ".h": { key: "h", label: "C/C++ Header" },
    ".hpp": { key: "h", label: "C/C++ Header" },
    ".sql": { key: "sql", label: "SQL" },
    ".json": { key: "json", label: "JSON" },
    ".xml": { key: "xml", label: "XML" },
    ".csproj": { key: "xml", label: "XML" },
    ".slnx": { key: "xml", label: "XML" },
    ".yaml": { key: "yaml", label: "YAML" },
    ".yml": { key: "yaml", label: "YAML" },
    ".sh": { key: "sh", label: "Shell" },
    ".bash": { key: "sh", label: "Shell" },
    ".ps1": { key: "ps1", label: "PowerShell" },
    ".md": { key: "md", label: "Markdown" },
    ".txt": { key: "txt", label: "Plain Text" },
    ".log": { key: "txt", label: "Log" }
  };

  const SUPPORTED_UPLOAD_EXTENSIONS = new Set([
    ".pdf", ".docx", ".rtf", ".xlsx", ".pptx", ".zip", ".png", ".jpg", ".jpeg", ".webp", ".gif",
    ...Object.keys(LANG_EXT_MAP)
  ]);

  const FILE_DETECTION_LABELS = {
    ".cs": "C# Source",
    ".cpp": "C++ Source",
    ".cc": "C++ Source",
    ".cxx": "C++ Source",
    ".c": "C Source",
    ".py": "Python",
    ".pdf": "PDF Document",
    ".docx": "Word Document",
    ".rtf": "Rich Text Document",
    ".xlsx": "Spreadsheet",
    ".pptx": "Presentation",
    ".zip": "ZIP Archive",
    ".png": "PNG Image",
    ".jpg": "JPEG Image",
    ".jpeg": "JPEG Image",
    ".webp": "WebP Image",
    ".gif": "GIF Image",
    ".sh": "Shell Script",
    ".bash": "Shell Script"
  };

  /** Reads the End of Central Directory record from a local .zip File to report file count before upload. */
  async function countZipEntriesFromFile(file) {
    try {
      const tailLen = Math.min(file.size, 65557);
      const buf = await file.slice(file.size - tailLen, file.size).arrayBuffer();
      const view = new DataView(buf);
      for (let i = buf.byteLength - 22; i >= 0; i--) {
        if (view.getUint32(i, true) === 0x06054b50) {
          const totalEntries = view.getUint16(i + 10, true);
          return totalEntries;
        }
      }
    } catch {
      return null;
    }
    return null;
  }

  /** Validates a picked file against supported proof formats and requirement rules before uploading. */
  function validateSelectedUploadFile(file, req) {
    if (!file) return null;
    const ext = file.name.includes(".") ? file.name.slice(file.name.lastIndexOf(".")).toLowerCase() : "";
    if (!ext || !SUPPORTED_UPLOAD_EXTENSIONS.has(ext)) {
      return `Unsupported file type '${ext || "(none)"}'. Upload code files, .zip archives, .pdf, .docx, or images.`;
    }
    if (req?.allowedExtensionsCsv) {
      const reqExts = req.allowedExtensionsCsv
        .split(",")
        .map((x) => x.trim().toLowerCase())
        .filter(Boolean);
      if (reqExts.length > 0 && !reqExts.includes(ext)) {
        return `File extension '${ext}' is not allowed for '${req.title}'. Allowed: ${reqExts.join(", ")}.`;
      }
    }
    const maxBytes = req?.maxFileSizeBytes || (25 * 1024 * 1024);
    if (file.size <= 0) {
      return "Selected file is empty (0 bytes).";
    }
    if (file.size > maxBytes) {
      return `File size (${formatBytes(file.size)}) exceeds the ${Math.max(1, Math.round(maxBytes / (1024 * 1024)))} MB limit.`;
    }
    return null;
  }

  /** Builds the detected type/language + size badge label shown under the File Upload picker. */
  async function describeSelectedUploadFile(file) {
    const ext = file.name.includes(".") ? file.name.slice(file.name.lastIndexOf(".")).toLowerCase() : "";
    const sizeText = formatBytes(file.size);
    if (ext === ".zip") {
      const entryCount = await countZipEntriesFromFile(file);
      return entryCount !== null
        ? `Detected: ZIP Archive · ${entryCount} ${entryCount === 1 ? "entry" : "entries"} · ${sizeText}`
        : `Detected: ZIP Archive · ${sizeText}`;
    }
    const label = FILE_DETECTION_LABELS[ext] || LANG_EXT_MAP[ext]?.label || (ext ? `${ext.slice(1).toUpperCase()} File` : "File");
    return `Detected: ${label} · ${sizeText}`;
  }

  const LANG_OPTIONS = [
    ["auto", "Auto-detect"],
    ["cs", "C# (.cs)"],
    ["js", "JavaScript (.js)"],
    ["ts", "TypeScript (.ts)"],
    ["jsx", "JSX (.jsx)"],
    ["tsx", "TSX (.tsx)"],
    ["html", "HTML (.html)"],
    ["css", "CSS (.css)"],
    ["py", "Python (.py)"],
    ["java", "Java (.java)"],
    ["cpp", "C++ (.cpp)"],
    ["c", "C (.c)"],
    ["h", "C/C++ Header (.h)"],
    ["sql", "SQL (.sql)"],
    ["json", "JSON (.json)"],
    ["xml", "XML (.xml)"],
    ["yaml", "YAML (.yaml)"],
    ["sh", "Shell (.sh)"],
    ["ps1", "PowerShell (.ps1)"],
    ["md", "Markdown (.md)"]
  ];

  function getLanguageDisplayName(key) {
    const found = LANG_OPTIONS.find(([k]) => k === String(key || "").toLowerCase());
    if (found && found[0] !== "auto") return found[1].replace(/\s*\(.*\)$/, "");
    return key ? String(key).toUpperCase() : "Plain Text";
  }

  /** Automatically infers language from filename extension or code content heuristics. */
  function detectCodeLanguage(content, fileName = "") {
    if (fileName) {
      const idx = fileName.lastIndexOf(".");
      if (idx >= 0) {
        const ext = fileName.slice(idx).toLowerCase();
        if (LANG_EXT_MAP[ext]) return LANG_EXT_MAP[ext];
      }
    }

    const trimmed = String(content || "").trim();
    if (!trimmed) return { key: "txt", label: "Plain Text" };
    const lower = trimmed.toLowerCase();

    if (((trimmed.startsWith("{") && trimmed.endsWith("}")) || (trimmed.startsWith("[") && trimmed.endsWith("]"))) && trimmed.includes('":')) {
      return { key: "json", label: "JSON" };
    }
    if (lower.startsWith("<!doctype html") || lower.includes("<html") || (lower.includes("<div") && lower.includes("</div>"))) {
      return { key: "html", label: "HTML" };
    }
    if (lower.startsWith("<?xml") || lower.includes("<project sdk=") || (trimmed.startsWith("<") && trimmed.includes("</") && !lower.includes("<div"))) {
      return { key: "xml", label: "XML" };
    }
    if (trimmed.includes("using System;") || trimmed.includes("namespace ") || (trimmed.includes("public ") && (trimmed.includes(" => ") || trimmed.includes("async Task")))) {
      return { key: "cs", label: "C#" };
    }
    if (trimmed.includes("System.out.println") || trimmed.includes("public static void main")) {
      return { key: "java", label: "Java" };
    }
    if (trimmed.includes("#include <") || trimmed.includes("std::")) {
      return trimmed.includes("std::") || trimmed.includes("iostream")
        ? { key: "cpp", label: "C++" }
        : { key: "c", label: "C" };
    }
    if (trimmed.includes("import React") || (trimmed.includes("return (") && trimmed.includes("className="))) {
      return trimmed.includes("interface ") ? { key: "tsx", label: "TSX" } : { key: "jsx", label: "JSX" };
    }
    if ((trimmed.includes("interface ") || trimmed.includes(": string") || trimmed.includes(": number")) && (trimmed.includes("export ") || trimmed.includes("const "))) {
      return { key: "ts", label: "TypeScript" };
    }
    if (trimmed.includes("const ") || trimmed.includes("function ") || trimmed.includes("console.log") || trimmed.includes("export default")) {
      return { key: "js", label: "JavaScript" };
    }
    if (trimmed.includes("def ") || trimmed.includes("elif ") || (trimmed.includes("import ") && !trimmed.includes(";") && trimmed.includes(":"))) {
      return { key: "py", label: "Python" };
    }
    if ((lower.includes("select ") && (lower.includes(" from ") || lower.includes(" where "))) || lower.includes("create table ") || lower.includes("insert into ")) {
      return { key: "sql", label: "SQL" };
    }
    if (trimmed.startsWith("#!/bin/") || trimmed.startsWith("#!/usr/bin/env")) {
      return { key: "sh", label: "Shell" };
    }
    if (trimmed.includes("$env:") || trimmed.includes("Invoke-RestMethod")) {
      return { key: "ps1", label: "PowerShell" };
    }
    if ((trimmed.includes(":root") || trimmed.includes("--")) && trimmed.includes("{") && trimmed.includes(":") && trimmed.includes(";")) {
      return { key: "css", label: "CSS" };
    }
    if (trimmed.startsWith("# ") || trimmed.includes("\n## ")) {
      return { key: "md", label: "Markdown" };
    }
    return { key: "txt", label: "Plain Text" };
  }

  /** Derives a clean human-readable display title from a filename while preserving exact filename separately. */
  function deriveTitleFromFileName(fileName) {
    if (!fileName) return "";
    const base = String(fileName).split(/[\\/]/).pop() || "";
    const dotIdx = base.lastIndexOf(".");
    const stem = dotIdx > 0 ? base.slice(0, dotIdx) : base;
    return stem
      .replace(/[-_.]+/g, " ")
      .replace(/([a-z0-9])([A-Z])/g, "$1 $2")
      .replace(/\s+/g, " ")
      .trim() || base;
  }

  function deriveTitleFromUrl(url) {
    try {
      const u = new URL(url);
      const segs = u.pathname.split("/").filter(Boolean);
      if (segs.length >= 2) return `${u.hostname}/${segs[0]}/${segs[1]}`;
      return u.hostname;
    } catch {
      return "";
    }
  }

  function detectLinkPlatform(url) {
    try {
      const parsed = new URL(url);
      const host = parsed.hostname.toLowerCase();
      const path = parsed.pathname.toLowerCase();
      if (host.includes("github.com")) return "GitHub Repository / PR";
      if (host.includes("docs.google.com")) {
        if (path.includes("/spreadsheets/")) return "Google Sheets";
        if (path.includes("/presentation/")) return "Google Slides";
        return "Google Docs";
      }
      if (host.includes("drive.google.com")) return "Google Drive";
      return "External Link";
    } catch {
      return "External Link";
    }
  }

  function escapeHtml(value) {
    return String(value ?? "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");
  }

  function formatDateTime(iso) {
    if (!iso) return "";
    const d = new Date(iso);
    if (Number.isNaN(d.getTime())) return iso;
    return d.toLocaleString(undefined, {
      month: "short",
      day: "numeric",
      hour: "numeric",
      minute: "2-digit"
    });
  }

  /**
   * Prettier-style client-side formatter supporting JSON, HTML/XML, SQL, and C#/JS/TS/Java/CSS brace languages.
   */
  function formatCodePrettier(code, langKey = "") {
    const raw = String(code ?? "").replace(/\r\n/g, "\n").trim();
    if (!raw) return "";
    const lang = String(langKey || "").toLowerCase();

    if (lang === "json") {
      try {
        return JSON.stringify(JSON.parse(raw), null, 2);
      } catch {
        return raw;
      }
    }

    if (lang === "sql") {
      return raw
        .replace(/\s+/g, " ")
        .replace(/\b(SELECT|FROM|WHERE|INNER JOIN|LEFT JOIN|RIGHT JOIN|GROUP BY|ORDER BY|HAVING|INSERT INTO|VALUES|UPDATE|SET|DELETE FROM)\b/gi,
          (m) => `\n${m.toUpperCase()}`)
        .replace(/,\s*/g, ",\n  ")
        .trim();
    }

    if (lang === "html" || lang === "xml") {
      const tokens = raw.replace(/>\s*</g, ">\n<").split("\n");
      let depth = 0;
      return tokens.map((token) => {
        const line = token.trim();
        if (!line) return "";
        if (/^<\/[^>]+>/.test(line)) depth = Math.max(0, depth - 1);
        const out = `${"  ".repeat(depth)}${line}`;
        if (/^<[^!?/][^>]*[^/]>$/.test(line) && !/<\/[^>]+>$/.test(line)) depth++;
        return out;
      }).filter(Boolean).join("\n");
    }

    // Generic brace/indent formatter for C#, JS/TS, Java, CSS, C/C++
    const indentSize = lang === "cs" || lang === "java" ? 4 : 2;
    const indentUnit = " ".repeat(indentSize);
    const lines = raw.replace(/\t/g, indentUnit).split("\n");
    const formatted = [];
    let depth = 0;

    for (let rawLine of lines) {
      let line = rawLine.trim();
      if (!line) {
        if (formatted.length > 0 && formatted[formatted.length - 1] !== "") {
          formatted.push("");
        }
        continue;
      }

      const isComment = line.startsWith("//") || line.startsWith("/*") || line.startsWith("*") || line.startsWith("#");
      if (!isComment) {
        // Normalize spacing around commas, operators, and braces outside strings.
        line = line.replace(/,([^\s])/g, ", $1");
        if (line.startsWith("}")) {
          depth = Math.max(0, depth - 1);
        }
      }

      formatted.push(`${indentUnit.repeat(depth)}${line}`);

      if (!isComment) {
        const opens = (line.match(/\{/g) || []).length;
        const closes = (line.match(/\}/g) || []).length;
        const net = opens - closes;
        if (line.startsWith("}")) {
          depth = Math.max(0, depth + net + 1);
        } else {
          depth = Math.max(0, depth + net);
        }
      }
    }

    return formatted.join("\n").trim();
  }

  /**
   * Renders a code line with Indent Rainbow guides, syntax highlighting, and Bracket Pair Colorization.
   */
  function renderVsCodeLineContent(rawLine, bracketState) {
    const lineStr = String(rawLine ?? "");
    const leadingMatch = lineStr.match(/^([ \t]+)/);
    let indentHtml = "";
    let rest = lineStr;

    if (leadingMatch) {
      const leading = leadingMatch[1].replace(/\t/g, "  ");
      rest = lineStr.slice(leadingMatch[1].length);
      const step = leading.length % 4 === 0 && leading.length >= 4 ? 4 : 2;
      let pos = 0;
      let level = 0;
      while (pos < leading.length) {
        const chunk = leading.slice(pos, pos + step);
        indentHtml += `<span class="indent-guide indent-d${level % 4}">${chunk}</span>`;
        pos += step;
        level++;
      }
    }

    // Tokenize line character-by-character for strings, comments, keywords, numbers, and paired brackets.
    let out = "";
    let i = 0;
    const len = rest.length;

    while (i < len) {
      const ch = rest[i];

      // Line comments (// or /// or #)
      if ((ch === "/" && rest[i + 1] === "/") || (ch === "#" && !rest.slice(i).startsWith("#include"))) {
        out += `<span class="tok-cmt">${escapeHtml(rest.slice(i))}</span>`;
        break;
      }

      // Quoted strings ("..." or '...')
      if (ch === '"' || ch === "'") {
        const quote = ch;
        let j = i + 1;
        while (j < len) {
          if (rest[j] === "\\") {
            j += 2;
            continue;
          }
          if (rest[j] === quote) {
            j++;
            break;
          }
          j++;
        }
        out += `<span class="tok-str">${escapeHtml(rest.slice(i, j))}</span>`;
        i = j;
        continue;
      }

      // Opening brackets
      if (ch === "{" || ch === "(" || ch === "[") {
        const depth = bracketState.stack.length % 4;
        const pairId = ++bracketState.nextId;
        bracketState.stack.push({ pairId, depth, ch });
        out += `<span class="brk brk-d${depth}" data-brk-id="${pairId}">${ch}</span>`;
        i++;
        continue;
      }

      // Closing brackets
      if (ch === "}" || ch === ")" || ch === "]") {
        const popped = bracketState.stack.pop();
        if (popped) {
          out += `<span class="brk brk-d${popped.depth}" data-brk-id="${popped.pairId}">${ch}</span>`;
        } else {
          out += `<span class="brk brk-d0">${ch}</span>`;
        }
        i++;
        continue;
      }

      // Word token (keyword / identifier / number)
      if (/[A-Za-z0-9_$]/.test(ch)) {
        let j = i + 1;
        while (j < len && /[A-Za-z0-9_$]/.test(rest[j])) j++;
        const word = rest.slice(i, j);
        if (/^(public|private|protected|internal|sealed|static|readonly|override|abstract|virtual|class|interface|record|struct|enum|namespace|using|async|await|return|const|let|var|function|def|import|from|export|default|if|else|elif|for|foreach|while|switch|case|break|continue|try|catch|finally|throw|new|true|false|null|SELECT|FROM|WHERE|INSERT|INTO|VALUES|UPDATE|SET|DELETE|CREATE|TABLE)$/.test(word)) {
          out += `<span class="tok-kw">${escapeHtml(word)}</span>`;
        } else if (/^\d+$/.test(word)) {
          out += `<span class="tok-num">${escapeHtml(word)}</span>`;
        } else {
          out += escapeHtml(word);
        }
        i = j;
        continue;
      }

      out += escapeHtml(ch);
      i++;
    }

    return indentHtml + out;
  }

  /** Wires hover partner highlighting for every colored bracket in a code container. */
  function wireBracketHover(container) {
    if (!container || container.dataset.brkWired) return;
    container.dataset.brkWired = "true";

    container.addEventListener("mouseover", (e) => {
      const brk = e.target.closest(".brk[data-brk-id]");
      if (!brk) return;
      const id = brk.dataset.brkId;
      container.querySelectorAll(`.brk[data-brk-id="${id}"]`).forEach((elItem) => elItem.classList.add("brk-active"));
    });

    container.addEventListener("mouseout", (e) => {
      const brk = e.target.closest(".brk[data-brk-id]");
      if (!brk) return;
      const id = brk.dataset.brkId;
      container.querySelectorAll(`.brk[data-brk-id="${id}"]`).forEach((elItem) => elItem.classList.remove("brk-active"));
    });
  }

  /** Escapes plain text and wraps any persisted annotation excerpts in colored <mark> tags. */
  function applyTextHighlights(rawText, annotations, blockIndex = null) {
    const text = rawText || "";
    if (!Array.isArray(annotations) || annotations.length === 0) {
      return escapeHtml(text);
    }

    const relevant = annotations.filter((a) =>
      a.annotationKind === "highlight" &&
      a.selectedText &&
      (blockIndex === null ||
        a.pageOrBlockIndex === blockIndex ||
        (a.fileType === "pdf" && a.pageOrBlockIndex === blockIndex + 1) ||
        a.pageOrBlockIndex === null)
    );

    const ranges = [];
    for (const ann of relevant) {
      const target = String(ann.selectedText);
      if (target.length < 2) continue;
      let start = Number.isInteger(ann.startOffset) ? ann.startOffset : -1;
      let end = Number.isInteger(ann.endOffset) ? ann.endOffset : -1;
      if (start < 0 || end <= start || text.slice(start, end) !== target) {
        start = text.indexOf(target);
        end = start + target.length;
      }
      if (start < 0 || ranges.some((range) => start < range.end && end > range.start)) continue;
      ranges.push({ start, end, ann });
    }
    ranges.sort((left, right) => left.start - right.start);

    let html = "";
    let cursor = 0;
    ranges.forEach(({ start, end, ann }) => {
      html += `${escapeHtml(text.slice(cursor, start))}<mark class="doc-highlight" style="--annotation-color:${escapeHtml(ann.highlightColor || "#f59e0b")}" data-ann-id="${escapeHtml(ann.id)}" title="${escapeHtml(ann.commentBody || "Highlighted excerpt")}">${escapeHtml(text.slice(start, end))}</mark>`;
      cursor = end;
    });
    return html + escapeHtml(text.slice(cursor));
  }

  /** Computes a GitHub-style unified line diff using longest common subsequence (LCS). */
  function computeLineDiff(oldText, newText) {
    const a = String(oldText ?? "").replace(/\r\n/g, "\n").split("\n");
    const b = String(newText ?? "").replace(/\r\n/g, "\n").split("\n");
    const m = a.length;
    const n = b.length;

    // Guard very large files from quadratic LCS memory blowup.
    if (m * n > 250000) {
      return [
        ...a.map((line, i) => ({ type: "del", oldNum: i + 1, newNum: null, text: line })),
        ...b.map((line, j) => ({ type: "add", oldNum: null, newNum: j + 1, text: line }))
      ];
    }

    const dp = Array.from({ length: m + 1 }, () => new Int32Array(n + 1));
    for (let i = m - 1; i >= 0; i--) {
      for (let j = n - 1; j >= 0; j--) {
        dp[i][j] = a[i] === b[j]
          ? 1 + dp[i + 1][j + 1]
          : Math.max(dp[i + 1][j], dp[i][j + 1]);
      }
    }

    const diff = [];
    let i = 0;
    let j = 0;
    while (i < m && j < n) {
      if (a[i] === b[j]) {
        diff.push({ type: "ctx", oldNum: i + 1, newNum: j + 1, text: a[i] });
        i++;
        j++;
      } else if (dp[i + 1][j] >= dp[i][j + 1]) {
        diff.push({ type: "del", oldNum: i + 1, newNum: null, text: a[i] });
        i++;
      } else {
        diff.push({ type: "add", oldNum: null, newNum: j + 1, text: b[j] });
        j++;
      }
    }
    while (i < m) {
      diff.push({ type: "del", oldNum: i + 1, newNum: null, text: a[i] });
      i++;
    }
    while (j < n) {
      diff.push({ type: "add", oldNum: null, newNum: j + 1, text: b[j] });
      j++;
    }
    return diff;
  }

  async function apiRequest(url, options = {}) {
    const isFormData = options.body instanceof FormData;
    const headers = isFormData
      ? (options.headers || {})
      : { "Content-Type": "application/json", ...(options.headers || {}) };

    const response = await fetch(url, { ...options, headers });
    if (response.status === 204) {
      return null;
    }

    const contentType = response.headers.get("content-type") || "";
    const payload = contentType.includes("application/json")
      ? await response.json()
      : await response.text();

    if (!response.ok) {
      const err = new Error(payload?.error || `Request failed (${response.status})`);
      err.status = response.status;
      err.payload = payload;
      throw err;
    }

    return payload;
  }

  let toastTimer = null;
  function showToast(message, variant = "info") {
    el.toastBanner.textContent = message;
    el.toastBanner.className = `toast toast-${variant}`;
    clearTimeout(toastTimer);
    toastTimer = setTimeout(() => el.toastBanner.classList.add("hidden"), 3800);
  }

  function getActiveGroup() {
    return state.groups.find((g) => g.id === state.selectedGroupId) || null;
  }

  function openModal(title, htmlContent, onMount, sizeMode = false) {
    el.modalDialog.classList.toggle("modal-wide", sizeMode === true || sizeMode === "wide");
    el.modalDialog.classList.toggle("modal-split", sizeMode === "split");
    el.modalTitle.textContent = title;
    el.modalBody.innerHTML = htmlContent;
    el.modalBackdrop.classList.remove("hidden");
    if (typeof onMount === "function") {
      onMount(el.modalBody);
    }
  }

  function closeModal() {
    el.modalBackdrop.classList.add("hidden");
    el.modalDialog.classList.remove("modal-wide", "modal-split");
    el.modalBody.innerHTML = "";
  }

  function closeThreadDrawer() {
    el.threadDrawerBackdrop.classList.add("hidden");
    el.threadDrawerBody.innerHTML = "";
  }

  function closeInlinePreview() {
    el.inlinePreviewBackdrop.classList.add("hidden");
    el.inlinePreviewBody.innerHTML = "";
  }

  /** Navigates from a linked module chip in a comment thread directly to the target task/requirement card. */
  async function jumpToLinkedModule(targetTaskId, targetRequirementId) {
    closeInlinePreview();
    closeThreadDrawer();
    closeModal();
    switchNavView("workspace");

    if (targetTaskId && state.selectedTask?.id !== targetTaskId) {
      await loadTaskDetail(targetTaskId);
    }

    setTimeout(() => {
      const targetRow = targetRequirementId
        ? el.checklistList.querySelector(`[data-req-id="${targetRequirementId}"]`)
        : el.activeTaskContainer;
      if (targetRow) {
        targetRow.scrollIntoView({ behavior: "smooth", block: "center" });
        targetRow.classList.add("module-jump-pulse");
        setTimeout(() => targetRow.classList.remove("module-jump-pulse"), 1800);
      }
    }, 60);
  }

  // --- Data Loading ---

  async function loadGroups(preferGroupId = null) {
    state.groups = await apiRequest("/api/groups");

    if (state.groups.length === 0) {
      state.selectedGroupId = null;
      state.allGroupTasks = [];
      state.tasks = [];
      state.selectedTask = null;
      renderGroupSelector();
      renderActiveGroup();
      renderGroupChart();
      renderTaskList();
      renderTaskDetail();
      return;
    }

    const exists = state.groups.some((g) => g.id === (preferGroupId || state.selectedGroupId));
    state.selectedGroupId = exists ? (preferGroupId || state.selectedGroupId) : state.groups[0].id;

    renderGroupSelector();
    renderActiveGroup();
    await loadTasksForSelectedGroup();
  }

  async function loadTasksForSelectedGroup(preferTaskId = null) {
    if (!state.selectedGroupId) return;

    state.allGroupTasks = await apiRequest(`/api/groups/${state.selectedGroupId}/tasks`);
    state.tasks = state.statusFilter
      ? state.allGroupTasks.filter((t) => t.status === state.statusFilter)
      : state.allGroupTasks;

    el.taskCountBadge.textContent = String(state.tasks.length);
    renderGroupSelector();
    renderGroupChart();
    renderTaskList();

    const targetId = preferTaskId || state.selectedTask?.id;
    const match = state.tasks.find((t) => t.id === targetId) || state.tasks[0] || null;
    if (match) {
      await loadTaskDetail(match.id);
    } else {
      state.selectedTask = null;
      renderTaskDetail();
    }
    if (state.currentUser) {
      refreshDeadlineNotifications();
      renderNotifications();
    }
  }

  async function loadTaskDetail(taskId) {
    state.selectedTask = await apiRequest(`/api/tasks/${taskId}`);
    el.blockerAlert.classList.add("hidden");
    renderTaskList();
    renderTaskDetail();
  }

  /** Refreshes background task timeline silently while keeping the inspect modal open. */
  async function loadTaskDetailSilently(taskId) {
    state.selectedTask = await apiRequest(`/api/tasks/${taskId}`);
    renderTaskDetail();
  }

  // --- Left Rail, Custom Space Switcher & Thumbnails ---

  function getGroupAvatarStyle(group) {
    const thumbUrl = resolveSpaceThumbnailUrl(group);
    if (thumbUrl) {
      return `background-image: url('${thumbUrl}'); color: transparent;`;
    }
    return `background-color: ${resolveSpaceTileColor(group)}; color: #ffffff;`;
  }

  function getGroupInitials(group) {
    const raw = (group?.courseCode || group?.name || "SP").trim();
    return raw.slice(0, 2).toUpperCase();
  }

  function renderSpaceThumbHtml(group, sizeClass = "space-thumb-sm") {
    const thumbUrl = resolveSpaceThumbnailUrl(group);
    const style = thumbUrl
      ? `background-image: url('${escapeHtml(thumbUrl)}');`
      : `background-color: ${resolveSpaceTileColor(group)}; color: #ffffff;`;
    const label = thumbUrl ? "" : escapeHtml(getGroupInitials(group));
    return `<span class="space-thumb ${sizeClass}" style="${style}">${label}</span>`;
  }

  function renderSpaceSwitcherOptions(query = "") {
    const needle = query.trim().toLowerCase();
    const filtered = state.groups.filter((g) =>
      !needle ||
      (g.courseCode || "").toLowerCase().includes(needle) ||
      (g.name || "").toLowerCase().includes(needle) ||
      (g.repositorySlug || "").toLowerCase().includes(needle)
    );

    if (filtered.length === 0) {
      el.spaceSwitcherList.innerHTML = `<p class="muted-text" style="padding: 10px;">No matching spaces.</p>`;
      return;
    }

    el.spaceSwitcherList.innerHTML = filtered.map((g) => {
      const isSelected = g.id === state.selectedGroupId;
      const count = g.id === state.selectedGroupId ? state.allGroupTasks.length : (g.taskCount ?? 0);
      return `
        <button type="button" class="space-option ${isSelected ? "active" : ""}" role="option" aria-selected="${isSelected}" data-space-id="${g.id}">
          ${renderSpaceThumbHtml(g, "space-thumb-sm")}
          <span class="space-option-body">
            <span class="space-option-title">
              <span class="space-switcher-code">${escapeHtml(g.courseCode)}</span>
              <span class="space-option-name">${escapeHtml(g.name)}</span>
            </span>
            <span class="space-option-meta">${count} ${count === 1 ? "task" : "tasks"}${g.repositorySlug ? ` · ${escapeHtml(g.repositorySlug)}` : ""}</span>
          </span>
          ${isSelected ? `<span class="space-option-check" aria-hidden="true">✓</span>` : ""}
        </button>
      `;
    }).join("");

    el.spaceSwitcherList.querySelectorAll("[data-space-id]").forEach((btn) => {
      btn.addEventListener("click", async () => {
        const nextId = btn.dataset.spaceId;
        closeSpaceSwitcher();
        if (nextId && nextId !== state.selectedGroupId) {
          state.selectedGroupId = nextId;
          state.selectedTask = null;
          renderGroupSelector();
          renderActiveGroup();
          await loadTasksForSelectedGroup();
        }
      });
    });
  }

  function openSpaceSwitcher() {
    el.spaceSearchInput.value = "";
    renderSpaceSwitcherOptions("");
    el.spaceSwitcherMenu.classList.remove("hidden");
    el.spaceSwitcherBtn.setAttribute("aria-expanded", "true");
    el.spaceSearchInput.focus();
  }

  function closeSpaceSwitcher() {
    el.spaceSwitcherMenu.classList.add("hidden");
    el.spaceSwitcherBtn.setAttribute("aria-expanded", "false");
  }

  function renderGroupSelector() {
    const active = getActiveGroup();
    if (!active) {
      el.spaceSwitcherAvatar.textContent = "--";
      el.spaceSwitcherAvatar.removeAttribute("style");
      el.spaceSwitcherCode.textContent = "None";
      el.spaceSwitcherName.textContent = "No spaces";
      el.spaceSwitcherCount.textContent = "0 tasks";
    } else {
      const thumbUrl = resolveSpaceThumbnailUrl(active);
      el.spaceSwitcherAvatar.setAttribute("style", getGroupAvatarStyle(active));
      el.spaceSwitcherAvatar.textContent = thumbUrl ? "" : getGroupInitials(active);
      el.spaceSwitcherCode.textContent = active.courseCode;
      el.spaceSwitcherName.textContent = active.name;
      const count = active.id === state.selectedGroupId ? state.allGroupTasks.length : (active.taskCount ?? 0);
      el.spaceSwitcherCount.textContent = `${count} ${count === 1 ? "task" : "tasks"}`;
    }

    if (!el.spaceSwitcherMenu.classList.contains("hidden")) {
      renderSpaceSwitcherOptions(el.spaceSearchInput.value);
    }
  }

  function renderActiveGroup() {
    const group = getActiveGroup();
    if (!group) {
      el.groupCourseBadge.textContent = "--";
      el.groupTitle.textContent = "No space selected";
      el.groupSlug.textContent = "";
      el.groupDescription.classList.add("hidden");
      el.memberList.innerHTML = "";
      state.selectedActorId = null;
      return;
    }

    el.groupCourseBadge.textContent = group.courseCode;
    el.groupTitle.textContent = group.name;
    el.groupSlug.textContent = group.repositorySlug;

    if (group.description && group.description.trim()) {
      el.groupDescription.textContent = group.description;
      el.groupDescription.classList.remove("hidden");
    } else {
      el.groupDescription.classList.add("hidden");
    }

    const members = group.members || [];
    const currentEmail = state.currentUser?.email?.toLowerCase() || "";
    const matchedMember = currentEmail
      ? members.find((m) => (m.email || "").toLowerCase() === currentEmail)
      : null;
    state.selectedActorId = matchedMember?.id || null;

    el.memberList.innerHTML = members.length === 0
      ? `<li class="muted-text">Add a member to submit and verify proofs.</li>`
      : members.map((m) => `
          <li class="member-item">
            <div class="member-info">
              <span class="avatar-badge">${escapeHtml(m.avatarInitials)}</span>
              <div class="member-meta">
                <div class="member-name">${escapeHtml(m.fullName)}</div>
                <div class="member-role-text">${escapeHtml(m.role)}</div>
              </div>
            </div>
            <button class="btn-ghost btn-xs btn-danger-text" data-remove-member="${m.id}" type="button" title="Remove member">Remove</button>
          </li>
        `).join("");
    el.btnAddMember.setAttribute("aria-label", `Add a member to ${group.name}`);

    el.memberList.querySelectorAll("[data-remove-member]").forEach((btn) => {
      btn.addEventListener("click", async () => {
        try {
          await apiRequest(`/api/groups/${group.id}/members/${btn.dataset.removeMember}`, { method: "DELETE" });
          showToast("Member removed.", "success");
          await loadGroups(group.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    });
  }

  function renderTaskList() {
    if (state.tasks.length === 0) {
      el.taskList.innerHTML = `<li class="muted-text">No tasks in this view.</li>`;
    } else {
      el.taskList.innerHTML = state.tasks.map((t) => {
        const gate = t.gateEvaluation;
        const isSelected = state.selectedTask?.id === t.id;
        const pct = gate.progressPercentage;
        const thumbHtml = t.coverUrl
          ? `<img class="task-list-thumb" src="${escapeHtml(t.coverUrl)}" alt="" />`
          : "";
        return `
          <li class="task-item ${isSelected ? "selected" : ""}" data-task-id="${t.id}">
            <div class="task-item-row">
              ${thumbHtml}
              <div class="task-item-copy">
                <div class="task-item-top">
                  <span class="task-number">#${t.taskNumber} · ${escapeHtml(t.priority)}</span>
                  <span class="status-badge status-${escapeHtml(t.status)}">${escapeHtml(formatLabel(t.status))}</span>
                </div>
                <p class="task-item-title">${escapeHtml(t.title)}</p>
                <div class="task-mini-progress">
                  <div class="mini-track" aria-hidden="true">
                    <div class="mini-fill ${pct === 100 ? "complete" : ""}" style="width: ${pct}%"></div>
                  </div>
                  <span class="mini-progress-label">${gate.satisfiedMandatoryCount}/${gate.mandatoryRequirements}</span>
                </div>
              </div>
            </div>
          </li>
        `;
      }).join("");

      el.taskList.querySelectorAll("[data-task-id]").forEach((row) => {
        row.addEventListener("click", () => loadTaskDetail(row.dataset.taskId));
      });
    }

    if (state.activeNav === "calendar") {
      renderCalendarView();
    } else if (state.activeNav === "spaces") {
      renderSpacesDirectory();
    }
  }

  function renderGroupChart() {
    const tasks = state.allGroupTasks || [];
    const total = tasks.length;
    const completedCount = tasks.filter((t) => t.status === "Completed").length;

    el.groupChartSummary.textContent = total === 0
      ? "0 tasks"
      : `${completedCount} of ${total} completed`;

    if (total === 0) {
      el.groupStatusChart.innerHTML = "";
      el.groupChartLegend.innerHTML = `<span class="legend-item">Create a task to track space progress.</span>`;
      return;
    }

    const order = ["Completed", "SubmittedForReview", "InProgress", "ChangesRequested", "Open"];
    const counts = Object.fromEntries(order.map((k) => [k, 0]));
    tasks.forEach((t) => {
      if (Object.prototype.hasOwnProperty.call(counts, t.status)) {
        counts[t.status] += 1;
      }
    });

    el.groupStatusChart.innerHTML = order
      .filter((k) => counts[k] > 0)
      .map((k) => {
        const pct = (counts[k] / total) * 100;
        return `<div class="stacked-segment seg-${k}" style="width: ${pct.toFixed(2)}%" title="${formatLabel(k)}: ${counts[k]}"></div>`;
      })
      .join("");

    el.groupChartLegend.innerHTML = order
      .filter((k) => counts[k] > 0)
      .map((k) => `
        <span class="legend-item">
          <span class="legend-dot seg-${k}"></span>
          ${counts[k]} ${escapeHtml(formatLabel(k))}
        </span>
      `)
      .join("");
  }

  const ACTIVITY_FILTER_GROUPS = {
    proofs: new Set(["ProofSubmitted", "ProofEdited"]),
    reviews: new Set(["ProofVerified", "ProofRejected", "ProofCommented", "CompletionBlocked", "TaskCompleted"]),
    requirements: new Set(["RequirementAdded", "RequirementRemoved"]),
    notes: new Set(["TaskCreated", "TaskUpdated", "StatusChanged"])
  };

  function renderTimeline(task) {
    const allEvents = task.timelineEvents || [];
    const allowedSet = ACTIVITY_FILTER_GROUPS[state.activityFilter];
    const events = allowedSet
      ? allEvents.filter((ev) => allowedSet.has(ev.eventType))
      : allEvents;

    el.activityCountBadge.textContent = String(events.length);

    if (allEvents.length === 0) {
      el.timelineList.innerHTML = `<li class="muted-text">No activity recorded yet.</li>`;
      return;
    }

    if (events.length === 0) {
      el.timelineList.innerHTML = `<li class="muted-text">No matching activity in this filter.</li>`;
      return;
    }

    el.timelineList.innerHTML = events.map((ev) => {
      const replyCount = Number(ev.replyCount || 0);
      const replyBadge = replyCount > 0
        ? `<span class="thread-open-pill" style="margin-top:4px;">${replyCount} ${replyCount === 1 ? "reply" : "replies"}</span>`
        : "";
      return `
        <li class="timeline-node thread-clickable" data-timeline-thread="${ev.id}" title="Click to open discussion thread">
          <span class="timeline-dot dot-${escapeHtml(ev.eventType)}" aria-hidden="true"></span>
          <div class="timeline-header">
            <span class="timeline-actor-line">
              <strong>${escapeHtml(ev.actorName)}</strong> · ${escapeHtml(formatTimelineVerb(ev.eventType))}
            </span>
            <span class="timeline-time">${escapeHtml(formatDateTime(ev.createdAtUtc))}</span>
          </div>
          <p class="timeline-summary">${escapeHtml(ev.summary)}</p>
          ${replyBadge}
        </li>
      `;
    }).join("");

    el.timelineList.querySelectorAll("[data-timeline-thread]").forEach((node) => {
      node.addEventListener("click", () => {
        const ev = events.find((item) => item.id === node.dataset.timelineThread);
        if (!ev) return;
        openCommentThreadDrawer({
          threadRootId: ev.id,
          threadKind: "timeline",
          task,
          rootAuthor: ev.actorName,
          rootTimestamp: ev.createdAtUtc,
          rootTitle: `${ev.actorName} · ${formatTimelineVerb(ev.eventType)}`,
          rootBody: ev.summary
        });
      });
    });
  }

  // --- Primary Column: Task Detail & Unified Checklist ---

  function renderTaskDetail() {
    const task = state.selectedTask;
    if (!task) {
      el.emptyDetailState.classList.remove("hidden");
      el.activeTaskContainer.classList.add("hidden");
      return;
    }

    el.emptyDetailState.classList.add("hidden");
    el.activeTaskContainer.classList.remove("hidden");

    el.detailTaskNumber.textContent = `#${task.taskNumber}`;
    el.detailStatusBadge.textContent = formatLabel(task.status);
    el.detailStatusBadge.className = `status-badge status-${task.status}`;
    el.detailPriorityBadge.textContent = `${task.priority} priority`;
    el.detailAssignee.textContent = task.assignedMemberName ? `Assigned to ${task.assignedMemberName}` : "Unassigned";

    if (task.dueDateUtc) {
      el.detailDueDate.textContent = `Due ${new Date(task.dueDateUtc).toLocaleDateString()}`;
      el.detailDueDate.classList.remove("hidden");
    } else {
      el.detailDueDate.classList.add("hidden");
    }

    el.detailTaskTitle.textContent = task.title;
    if (task.description && task.description.trim()) {
      el.detailTaskDescription.textContent = task.description;
      el.detailTaskDescription.classList.remove("hidden");
    } else {
      el.detailTaskDescription.classList.add("hidden");
    }

    // Compact square-rounded task thumbnail preview in detail header
    if (task.coverPhoto?.contentUrl) {
      el.taskCoverImg.src = task.coverPhoto.contentUrl;
      el.taskCoverImg.alt = task.coverPhoto.fileName || "Task thumbnail";
      el.btnInspectCover.classList.remove("hidden");
      el.btnInspectCover.onclick = () => openInspectAttachmentModal(task, {
        id: task.coverPhoto.id,
        fileName: task.coverPhoto.fileName,
        inspectUrl: `/api/tasks/${task.id}/attachments/${task.coverPhoto.id}/inspect`
      });
    } else {
      el.btnInspectCover.classList.add("hidden");
      el.taskCoverImg.src = "";
      el.btnInspectCover.onclick = null;
    }

    // Optional starter reference files (decongested clean file cards with inline preview)
    const refs = task.referenceFiles || [];
    if (refs.length > 0) {
      el.taskReferenceStrip.classList.remove("hidden");
      el.taskReferenceList.innerHTML = refs.map((ref) => {
        const extLabel = (ref.fileName && ref.fileName.includes("."))
          ? ref.fileName.split(".").pop().toUpperCase().slice(0, 5)
          : "FILE";
        const typeBadge = ref.languageDisplayName || extLabel;
        return `
          <div class="task-ref-chip">
            <div class="task-ref-main">
              <span class="proof-type-tile">${escapeHtml(typeBadge)}</span>
              <div class="proof-entry-main">
                <div class="proof-entry-top">
                  <button type="button" class="task-ref-link proof-evidence-link" data-inspect-ref="${ref.id}">${escapeHtml(ref.fileName)}</button>
                  <span class="proof-size-chip">${escapeHtml(formatBytes(ref.fileSizeBytes))}</span>
                </div>
                ${ref.uploadedByName ? `<div class="proof-entry-sub">Added by ${escapeHtml(ref.uploadedByName)}</div>` : ""}
              </div>
            </div>
            <div class="task-ref-actions">
              <button type="button" class="btn btn-secondary btn-xs" data-inspect-ref="${ref.id}">View</button>
              <button type="button" class="btn-ghost btn-xs btn-danger-text" data-delete-ref="${ref.id}" aria-label="Remove ${escapeHtml(ref.fileName)}">Remove</button>
            </div>
          </div>
        `;
      }).join("");

      el.taskReferenceList.querySelectorAll("[data-inspect-ref]").forEach((btn) => {
        btn.addEventListener("click", () => {
          const att = refs.find((r) => r.id === btn.dataset.inspectRef);
          if (att) openInspectAttachmentModal(task, att);
        });
      });

      el.taskReferenceList.querySelectorAll("[data-delete-ref]").forEach((btn) => {
        btn.addEventListener("click", async () => {
          try {
            const actorParam = state.selectedActorId ? `?actorMemberId=${state.selectedActorId}` : "";
            await apiRequest(`/api/tasks/${task.id}/attachments/${btn.dataset.deleteRef}${actorParam}`, { method: "DELETE" });
            showToast("Reference file removed.", "success");
            await loadTasksForSelectedGroup(task.id);
          } catch (err) {
            showToast(err.message, "error");
          }
        });
      });
    } else {
      el.taskReferenceStrip.classList.add("hidden");
      el.taskReferenceList.innerHTML = "";
    }

    const workflowStages = ["Open", "InProgress", "SubmittedForReview", "ChangesRequested"];
    if (workflowStages.includes(task.status)) {
      el.taskStatusSelect.value = task.status;
    } else {
      el.taskStatusSelect.selectedIndex = -1;
    }

    const gate = task.gateEvaluation;
    el.gateCountSummary.textContent = `${gate.satisfiedMandatoryCount}/${gate.mandatoryRequirements} mandatory verified`;

    if (task.status === "Completed") {
      el.gateBanner.className = "gate-bar gate-unlocked";
      el.gateBannerTitle.textContent = "Task completed";
      el.gateBannerSubtitle.textContent = "All mandatory checklist requirements are satisfied.";
      el.btnMarkCompleted.disabled = true;
      el.btnMarkCompleted.classList.add("btn-locked");
      el.btnMarkCompleted.textContent = "Completed";
      el.btnMarkCompleted.title = "Task is completed. Change stage above to reopen.";
    } else if (gate.canComplete) {
      el.gateBanner.className = "gate-bar gate-unlocked";
      el.gateBannerTitle.textContent = "Ready to complete";
      el.gateBannerSubtitle.textContent = gate.mandatoryRequirements === 0
        ? "No mandatory requirements block completion."
        : "Every mandatory requirement has passed verification.";
      el.btnMarkCompleted.disabled = false;
      el.btnMarkCompleted.classList.remove("btn-locked");
      el.btnMarkCompleted.textContent = "Mark Completed";
      el.btnMarkCompleted.title = "Mark this task Completed.";
    } else {
      el.gateBanner.className = "gate-bar gate-locked";
      el.gateBannerTitle.textContent = "Completion locked";
      const blockerPreview = gate.blockers.slice(0, 2).map((b) => `'${b.title}'`).join(" and ");
      const remainder = gate.blockers.length > 2 ? ` (+${gate.blockers.length - 2} more)` : "";
      el.gateBannerSubtitle.textContent = `Satisfy ${blockerPreview}${remainder} in the checklist below to unlock.`;
      el.btnMarkCompleted.disabled = true;
      el.btnMarkCompleted.classList.add("btn-locked");
      el.btnMarkCompleted.textContent = "Completion Locked";
      el.btnMarkCompleted.title = `Locked until ${gate.blockers.length} mandatory item(s) are satisfied.`;
    }

    renderUnifiedChecklist(task);
    renderTimeline(task);
  }

  /** Formats requirement rule summary into a concise human-readable line without raw CSV extension walls. */
  function formatRequirementRule(req) {
    if (req.kind === "File") {
      const mb = req.maxFileSizeBytes ? Math.max(1, Math.round(req.maxFileSizeBytes / (1024 * 1024))) : 10;
      const rawCsv = (req.allowedExtensionsCsv || "").trim();
      const exts = rawCsv ? rawCsv.split(",").map((x) => x.trim().toLowerCase()).filter(Boolean) : [];
      let formatLabel = "Files, docs, code & ZIP";
      if (exts.length > 0 && exts.length <= 3) {
        formatLabel = exts.join(", ");
      } else if (exts.length > 3) {
        const docs = new Set([".pdf", ".docx", ".rtf", ".xlsx", ".pptx", ".html", ".htm", ".txt", ".md"]);
        const imgs = new Set([".png", ".jpg", ".jpeg", ".webp", ".gif"]);
        const hasDocs = exts.some((x) => docs.has(x));
        const hasImgs = exts.some((x) => imgs.has(x));
        const hasZip = exts.includes(".zip");
        const hasCode = exts.some((x) => !docs.has(x) && !imgs.has(x) && x !== ".zip");
        if (hasDocs && hasCode && hasZip && hasImgs) {
          formatLabel = "Files, docs, code & ZIP";
        } else {
          const cats = [];
          if (hasDocs) cats.push("Docs");
          if (hasCode) cats.push("Code");
          if (hasZip) cats.push("ZIP");
          if (hasImgs) cats.push("Images");
          formatLabel = cats.length > 1
            ? `${cats.slice(0, -1).join(", ")} & ${cats[cats.length - 1]}`
            : (cats[0] || "Allowed files");
        }
      }
      const verifyNote = req.requireReviewerVerification ? " · Reviewer verification" : "";
      return `${formatLabel} · ≤ ${mb} MB${verifyNote}`;
    }

    return req.ruleDescription || "";
  }

  function renderUnifiedChecklist(task) {
    // Always display latest requirements first (newest CreatedAtUtc / highest OrderIndex on top).
    const reqs = [...(task.requirements || [])].sort((a, b) => {
      const timeDiff = new Date(b.createdAtUtc || 0).getTime() - new Date(a.createdAtUtc || 0).getTime();
      if (timeDiff !== 0) return timeDiff;
      return (b.orderIndex || 0) - (a.orderIndex || 0);
    });
    const subs = task.proofSubmissions || [];

    if (reqs.length === 0) {
      el.checklistList.innerHTML = `<li class="muted-text">No checklist requirements yet. Click <strong>+ Add Requirement</strong> to require proof before completion.</li>`;
      return;
    }

    el.checklistList.innerHTML = reqs.map((req) => {
      const attached = subs.filter((s) => s.requirementId === req.id);
      const stateInfo = resolveRequirementState(req, attached);
      const proofTrayHtml = attached.length === 0
        ? ""
        : `<div class="proof-tray">${attached.map((s) => renderProofEntry(s)).join("")}</div>`;

      return `
        <li class="checklist-item" data-req-id="${req.id}">
          <div class="checklist-header">
            <div class="checklist-copy">
              <div class="checklist-title-row">
                <h3 class="checklist-title">${escapeHtml(req.title)}</h3>
                <span class="req-state ${stateInfo.cssClass}">${escapeHtml(stateInfo.label)}</span>
              </div>
              <p class="checklist-rule" title="${escapeHtml(req.allowedExtensionsCsv || req.ruleDescription || "")}">
                ${escapeHtml(formatLabel(req.kind))} · ${req.isMandatory ? "Required" : "Optional"} · ${escapeHtml(formatRequirementRule(req))}
              </p>
              ${req.description && req.description.trim() ? `<p class="req-module-desc"><span class="req-module-desc-label">Module Description:</span> ${escapeHtml(req.description)}</p>` : ""}
              ${!req.isSatisfied && req.blockerReason ? `<p class="checklist-rule">${escapeHtml(req.blockerReason)}</p>` : ""}
            </div>

            <div class="checklist-actions">
              <button class="btn btn-primary btn-sm" data-submit-req="${req.id}" type="button">Attach Proof</button>
              <button class="btn-ghost btn-xs btn-danger-text" data-delete-req="${req.id}" type="button">Remove</button>
            </div>
          </div>
          ${proofTrayHtml}
        </li>
      `;
    }).join("");

    el.checklistList.querySelectorAll("[data-submit-req]").forEach((btn) => {
      btn.addEventListener("click", () => {
        const req = reqs.find((r) => r.id === btn.dataset.submitReq);
        if (req) openAttachOrEditProofModal(task, req, null);
      });
    });

    el.checklistList.querySelectorAll("[data-delete-req]").forEach((btn) => {
      btn.addEventListener("click", async () => {
        try {
          const actorParam = state.selectedActorId ? `?actorMemberId=${state.selectedActorId}` : "";
          await apiRequest(`/api/tasks/${task.id}/requirements/${btn.dataset.deleteReq}${actorParam}`, { method: "DELETE" });
          showToast("Requirement removed.", "success");
          await loadTasksForSelectedGroup(task.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    });

    // Clicking proof filename/title OR Verify opens the in-app Verify & Inspect modal.
    el.checklistList.querySelectorAll("[data-inspect-sub]").forEach((trigger) => {
      trigger.addEventListener("click", (e) => {
        e.preventDefault();
        const sub = subs.find((item) => item.id === trigger.dataset.inspectSub);
        if (sub) openInspectProofModal(task, sub);
      });
    });

    el.checklistList.querySelectorAll("[data-edit-sub]").forEach((btn) => {
      btn.addEventListener("click", () => {
        const sub = subs.find((item) => item.id === btn.dataset.editSub);
        const req = reqs.find((r) => r.id === sub?.requirementId);
        if (sub && req) openAttachOrEditProofModal(task, req, sub);
      });
    });

    el.checklistList.querySelectorAll("[data-reject-sub]").forEach((btn) => {
      btn.addEventListener("click", () => openRejectSubmissionModal(task.id, btn.dataset.rejectSub));
    });

    el.checklistList.querySelectorAll("[data-delete-sub]").forEach((btn) => {
      btn.addEventListener("click", async () => {
        try {
          const actorParam = state.selectedActorId ? `?actorMemberId=${state.selectedActorId}` : "";
          await apiRequest(`/api/tasks/${task.id}/submissions/${btn.dataset.deleteSub}${actorParam}`, { method: "DELETE" });
          showToast("Proof removed.", "success");
          await loadTasksForSelectedGroup(task.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    });
  }

  function resolveRequirementState(req, attached) {
    if (req.isSatisfied) {
      return { label: "Verified", cssClass: "verified" };
    }
    if (attached.some((s) => s.verificationStatus === "Pending")) {
      return { label: "Pending Review", cssClass: "pending" };
    }
    if (attached.length > 0 && attached.every((s) => s.verificationStatus === "Rejected")) {
      return { label: "Changes Needed", cssClass: "rejected" };
    }
    return { label: "Missing", cssClass: "missing" };
  }

  function resolveProofTypeBadge(s) {
    const artifact = s.artifactType || s.kind;
    if (artifact === "CodeSnippet") {
      return (s.codeLanguageDisplayName || getLanguageDisplayName(s.codeLanguage) || "CODE").slice(0, 6);
    }
    if (artifact === "Link") return "LINK";
    if (artifact === "Approval") return "SIGN";
    if (artifact === "TextNote") return "NOTE";
    if (s.originalFileName && s.originalFileName.includes(".")) {
      return s.originalFileName.split(".").pop().toUpperCase().slice(0, 5);
    }
    return "FILE";
  }

  function renderProofEntry(s) {
    const artifact = s.artifactType || s.kind;
    const typeTile = resolveProofTypeBadge(s);
    const statusClass = s.verificationStatus === "Verified"
      ? "verified"
      : s.verificationStatus === "Rejected"
        ? "rejected"
        : "pending";
    const statusText = formatLabel(s.verificationStatus);

    let titleText = s.title || s.originalFileName || s.externalUrl || "Submitted proof";
    if (artifact === "TextNote" && !s.title) {
      titleText = "Written Note";
    }

    const sizeHtml = s.fileSizeBytes
      ? `<span class="proof-size-chip">${escapeHtml(formatBytes(s.fileSizeBytes))}</span>`
      : "";

    const metaParts = [
      escapeHtml(s.submittedByName),
      escapeHtml(formatDateTime(s.submittedAtUtc))
    ];
    if (artifact === "File" && s.originalFileName && s.title && s.title !== s.originalFileName) {
      metaParts.push(escapeHtml(s.originalFileName));
    }
    if (s.updatedAtUtc) {
      metaParts.push(`edited ${escapeHtml(formatDateTime(s.updatedAtUtc))}`);
    }
    if (s.verifiedByName) {
      const notePreview = s.verificationNotes ? `: ${escapeHtml(s.verificationNotes)}` : "";
      metaParts.push(`${escapeHtml(statusText)} by ${escapeHtml(s.verifiedByName)}${notePreview}`);
    }

    const subtitleNote = (s.textContent && artifact !== "CodeSnippet")
      ? `<p class="proof-note-text" title="${escapeHtml(s.textContent)}">${escapeHtml(s.textContent)}</p>`
      : "";

    const inspectBtnLabel = s.verificationStatus === "Verified" ? "View" : "Verify";
    const inspectBtnClass = s.verificationStatus === "Verified" ? "btn btn-secondary btn-xs" : "btn btn-success btn-xs";
    const canEdit = artifact !== "Approval";

    return `
      <div class="proof-entry">
        <div class="proof-entry-left">
          <span class="proof-type-tile">${escapeHtml(typeTile)}</span>
          <div class="proof-entry-main">
            <div class="proof-entry-top">
              <a href="#" class="proof-evidence-link" data-inspect-sub="${s.id}">${escapeHtml(titleText)}</a>
              ${sizeHtml}
              <span class="req-state ${statusClass}">${escapeHtml(statusText)}</span>
            </div>
            <div class="proof-entry-sub">${metaParts.join(" · ")}</div>
            ${subtitleNote}
          </div>
        </div>
        <div class="proof-entry-actions">
          <button class="${inspectBtnClass}" data-inspect-sub="${s.id}" type="button">${inspectBtnLabel}</button>
          ${canEdit ? `<button class="btn btn-secondary btn-xs" data-edit-sub="${s.id}" type="button">Edit</button>` : ""}
          ${s.verificationStatus === "Pending" ? `<button class="btn btn-secondary btn-xs btn-danger-text" data-reject-sub="${s.id}" type="button">Reject</button>` : ""}
          <button class="btn-ghost btn-xs btn-danger-text" data-delete-sub="${s.id}" type="button">Remove</button>
        </div>
      </div>
    `;
  }

  // --- Upgraded Attach / Edit Proof Modal (Multi-Source Tabs) ---

  function openAttachOrEditProofModal(task, req, existingSub = null) {
    if (!state.currentUser && !state.selectedActorId) {
      showToast("Please sign in before submitting proof.", "error");
      return;
    }

    const isEdit = Boolean(existingSub);

    // Approval requirements keep their dedicated sign-off flow.
    if (req.kind === "Approval" && !isEdit) {
      openApprovalModal(task, req);
      return;
    }

    // TextNote editing or creation still supports tabs if desired, or clean note/code/link.
    const existingArtifact = existingSub ? (existingSub.artifactType || existingSub.kind) : null;
    const initialTab = isEdit
      ? (existingArtifact === "Link" ? "link" : existingArtifact === "CodeSnippet" ? "code" : existingArtifact === "TextNote" ? "note" : "file")
      : (req.kind === "Link" ? "link" : req.kind === "TextNote" ? "note" : "file");

    const allowMultiSource = !isEdit && req.kind !== "Link";
    const tabsHtml = allowMultiSource ? `
      <div class="modal-tabs" role="tablist" aria-label="Proof source">
        <button type="button" class="modal-tab ${initialTab === "file" ? "active" : ""}" data-proof-tab="file">File Upload</button>
        <button type="button" class="modal-tab ${initialTab === "link" ? "active" : ""}" data-proof-tab="link">External Link</button>
        <button type="button" class="modal-tab ${initialTab === "code" ? "active" : ""}" data-proof-tab="code">Code Snippet</button>
        ${req.kind === "TextNote" ? `<button type="button" class="modal-tab ${initialTab === "note" ? "active" : ""}" data-proof-tab="note">Written Note</button>` : ""}
      </div>
    ` : "";

    const modalHeading = isEdit ? `Edit ${formatLabel(existingArtifact)} proof` : `Attach proof — ${req.title}`;

    openModal(modalHeading, `
      <p class="muted-text" style="margin-bottom: 12px;">${escapeHtml(req.ruleDescription)}</p>
      ${tabsHtml}
      <form id="multiProofForm" class="form-stack">
        <div id="proofTabFields" class="form-stack"></div>
        ${!isEdit ? `
          <label class="checkbox-row">
            <input type="checkbox" name="promoteToReview" />
            Move task stage to In Review
          </label>
        ` : `<p class="muted-text">Saving edits resets verification status to Pending Review and logs a Proof Edited event.</p>`}
        <div class="modal-footer">
          <button type="button" class="btn btn-secondary" data-cancel-modal>Cancel</button>
          <button type="submit" class="btn btn-primary">${isEdit ? "Save changes" : "Attach proof"}</button>
        </div>
      </form>
    `, (root) => {
      let activeTab = initialTab;
      let fileValidationErrorMsg = null;
      const fieldsContainer = root.querySelector("#proofTabFields");
      const acceptCsv = Array.from(SUPPORTED_UPLOAD_EXTENSIONS).join(",");

      function renderTabFields() {
        fileValidationErrorMsg = null;
        if (activeTab === "file") {
          fieldsContainer.innerHTML = `
            <label class="field-label">${isEdit ? "Replace file (optional)" : "Choose code file, .zip archive, document, or image *"}
              <input id="proofFileInput" name="file" type="file" class="text-input" accept="${acceptCsv}" ${isEdit ? "" : "required"} />
            </label>
            <div id="fileDetectedRow" class="file-upload-meta-row hidden">
              <span id="fileDetectedBadge" class="proof-inline-badge"></span>
            </div>
            <p id="fileValidationError" class="file-validation-error hidden"></p>
            <label class="field-label">Display title (auto-generated if left blank)
              <input id="proofTitleInput" name="title" class="text-input" value="${escapeHtml(existingSub?.title || "")}" placeholder="Auto-filled from selected filename..." />
            </label>
            <label class="field-label">Notes (optional)
              <input name="notes" class="text-input" value="${escapeHtml(existingSub?.textContent || "")}" placeholder="e.g., Added module source or directory archive" />
            </label>
          `;
          const fileInput = fieldsContainer.querySelector("#proofFileInput");
          const titleInput = fieldsContainer.querySelector("#proofTitleInput");
          const badgeRow = fieldsContainer.querySelector("#fileDetectedRow");
          const badge = fieldsContainer.querySelector("#fileDetectedBadge");
          const errorBox = fieldsContainer.querySelector("#fileValidationError");
          let manualTitleEdited = Boolean(existingSub?.title);
          titleInput.addEventListener("input", () => {
            manualTitleEdited = titleInput.value.trim().length > 0;
          });
          fileInput.addEventListener("change", async () => {
            const picked = fileInput.files?.[0];
            if (!picked) {
              fileValidationErrorMsg = null;
              badgeRow.classList.add("hidden");
              errorBox.classList.add("hidden");
              return;
            }
            if (!manualTitleEdited) {
              titleInput.value = deriveTitleFromFileName(picked.name);
            }
            badge.textContent = await describeSelectedUploadFile(picked);
            badgeRow.classList.remove("hidden");

            fileValidationErrorMsg = validateSelectedUploadFile(picked, req);
            if (fileValidationErrorMsg) {
              errorBox.textContent = fileValidationErrorMsg;
              errorBox.classList.remove("hidden");
            } else {
              errorBox.classList.add("hidden");
            }
          });
        } else if (activeTab === "link") {
          const detected = existingSub?.externalUrl ? detectLinkPlatform(existingSub.externalUrl) : "External Link";
          fieldsContainer.innerHTML = `
            <label class="field-label">Link URL (GitHub, Google Docs/Sheets/Slides/Drive, or Web) *
              <input id="linkUrlInput" name="externalUrl" type="url" class="text-input" required value="${escapeHtml(existingSub?.externalUrl || "")}" placeholder="https://github.com/org/repo/pull/14" />
            </label>
            <div><span id="linkPlatformBadge" class="proof-inline-badge">${escapeHtml(detected)}</span></div>
            <label class="field-label">Display title (auto-generated if left blank)
              <input id="linkTitleInput" name="title" class="text-input" value="${escapeHtml(existingSub?.title || "")}" placeholder="Auto-filled from URL or enter custom title..." />
            </label>
            <label class="field-label">Notes (optional)
              <input name="notes" class="text-input" value="${escapeHtml(existingSub?.textContent || "")}" placeholder="Summary of linked evidence" />
            </label>
          `;
          const urlInput = fieldsContainer.querySelector("#linkUrlInput");
          const titleInput = fieldsContainer.querySelector("#linkTitleInput");
          const badge = fieldsContainer.querySelector("#linkPlatformBadge");
          let manualTitleEdited = Boolean(existingSub?.title);
          titleInput.addEventListener("input", () => {
            manualTitleEdited = titleInput.value.trim().length > 0;
          });
          urlInput.addEventListener("input", () => {
            badge.textContent = detectLinkPlatform(urlInput.value);
            if (!manualTitleEdited) {
              titleInput.value = deriveTitleFromUrl(urlInput.value);
            }
          });
        } else if (activeTab === "code") {
          const currentLang = existingSub?.codeLanguage || "auto";
          const initialDetected = existingSub?.textContent
            ? detectCodeLanguage(existingSub.textContent, existingSub.title || "")
            : { key: "txt", label: "Auto-detect" };
          fieldsContainer.innerHTML = `
            <label class="field-label">Display title (optional — auto-generated if blank)
              <input id="codeTitleInput" name="title" class="text-input" value="${escapeHtml(existingSub?.title || "")}" placeholder="e.g., StudentCrudController.cs" />
            </label>
            <div class="section-top-row" style="gap: 10px;">
              <label class="field-label" style="flex: 1;">Language
                <select id="codeLangSelect" name="codeLanguage" class="select-input">
                  ${LANG_OPTIONS.map(([val, lbl]) => `<option value="${val}" ${currentLang === val ? "selected" : ""}>${lbl}</option>`).join("")}
                </select>
              </label>
              <div style="padding-top: 18px; display: flex; gap: 6px; align-items: center;">
                <span id="codeDetectedBadge" class="proof-inline-badge">Detected: ${escapeHtml(initialDetected.label)}</span>
                <button id="btnFormatSnippetInput" class="btn btn-secondary btn-xs" type="button">Format Code</button>
              </div>
            </div>
            <label class="field-label">Code snippet *
              <textarea id="codeContentInput" name="codeContent" class="textarea-input code-editor-input" required placeholder="Paste or type your code proof here...">${escapeHtml(existingSub?.textContent || "")}</textarea>
            </label>
          `;
          const codeInput = fieldsContainer.querySelector("#codeContentInput");
          const titleInput = fieldsContainer.querySelector("#codeTitleInput");
          const langSelect = fieldsContainer.querySelector("#codeLangSelect");
          const badge = fieldsContainer.querySelector("#codeDetectedBadge");
          const formatBtn = fieldsContainer.querySelector("#btnFormatSnippetInput");

          const refreshAutoLanguage = () => {
            const detected = detectCodeLanguage(codeInput.value, titleInput.value);
            badge.textContent = `Detected: ${detected.label}`;
            if (langSelect.value === "auto" || !langSelect.dataset.userOverridden) {
              if (detected.key !== "txt" && LANG_OPTIONS.some(([k]) => k === detected.key)) {
                langSelect.value = detected.key;
              }
            }
          };

          formatBtn.addEventListener("click", () => {
            const langKey = langSelect.value === "auto"
              ? detectCodeLanguage(codeInput.value, titleInput.value).key
              : langSelect.value;
            codeInput.value = formatCodePrettier(codeInput.value, langKey);
            refreshAutoLanguage();
          });

          langSelect.addEventListener("change", () => {
            if (langSelect.value === "auto") {
              delete langSelect.dataset.userOverridden;
              refreshAutoLanguage();
            } else {
              langSelect.dataset.userOverridden = "true";
              badge.textContent = `Selected: ${getLanguageDisplayName(langSelect.value)}`;
            }
          });
          codeInput.addEventListener("input", refreshAutoLanguage);
          titleInput.addEventListener("input", refreshAutoLanguage);
        } else {
          fieldsContainer.innerHTML = `
            <label class="field-label">Written proof note *
              <textarea name="textContent" class="textarea-input" required placeholder="Document test results, design notes, or checklist evidence...">${escapeHtml(existingSub?.textContent || "")}</textarea>
            </label>
          `;
        }
      }

      renderTabFields();

      root.querySelectorAll("[data-proof-tab]").forEach((tabBtn) => {
        tabBtn.addEventListener("click", () => {
          root.querySelectorAll("[data-proof-tab]").forEach((b) => b.classList.remove("active"));
          tabBtn.classList.add("active");
          activeTab = tabBtn.dataset.proofTab;
          renderTabFields();
        });
      });

      root.querySelector("[data-cancel-modal]").addEventListener("click", closeModal);

      root.querySelector("#multiProofForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const fd = new FormData(e.target);

        try {
          if (activeTab === "file" && fileValidationErrorMsg) {
            showToast(fileValidationErrorMsg, "error");
            return;
          }

          if (isEdit) {
            if (activeTab === "file") {
              const editFd = new FormData();
              if (state.selectedActorId) editFd.append("actorMemberId", state.selectedActorId);
              editFd.append("title", fd.get("title") || "");
              editFd.append("notes", fd.get("notes") || "");
              const fileInput = fd.get("file");
              if (fileInput && fileInput.size > 0) {
                const invalidMsg = validateSelectedUploadFile(fileInput, req);
                if (invalidMsg) {
                  showToast(invalidMsg, "error");
                  return;
                }
                editFd.append("file", fileInput);
              }
              await apiRequest(`/api/tasks/${task.id}/submissions/${existingSub.id}`, {
                method: "PUT",
                body: editFd
              });
            } else {
              await apiRequest(`/api/tasks/${task.id}/submissions/${existingSub.id}`, {
                method: "PUT",
                body: JSON.stringify({
                  actorMemberId: state.selectedActorId || null,
                  title: fd.get("title") || null,
                  externalUrl: fd.get("externalUrl") || null,
                  codeLanguage: fd.get("codeLanguage") || null,
                  textContent: fd.get("codeContent") ?? fd.get("textContent") ?? fd.get("notes") ?? null
                })
              });
            }
            showToast("Proof updated.", "success");
          } else if (activeTab === "file") {
            const pickedFile = fd.get("file");
            const invalidMsg = validateSelectedUploadFile(pickedFile, req);
            if (invalidMsg) {
              showToast(invalidMsg, "error");
              return;
            }
            fd.append("requirementId", req.id);
            if (state.selectedActorId) fd.append("submittedByMemberId", state.selectedActorId);
            fd.set("promoteToReview", String(fd.get("promoteToReview") === "on"));
            await apiRequest(`/api/tasks/${task.id}/submissions/file`, { method: "POST", body: fd });
            showToast("File proof attached.", "success");
          } else if (activeTab === "link") {
            await apiRequest(`/api/tasks/${task.id}/submissions/link`, {
              method: "POST",
              body: JSON.stringify({
                requirementId: req.id,
                submittedByMemberId: state.selectedActorId,
                externalUrl: fd.get("externalUrl"),
                title: fd.get("title") || null,
                notes: fd.get("notes"),
                promoteToReview: fd.get("promoteToReview") === "on"
              })
            });
            showToast("Link proof attached.", "success");
          } else if (activeTab === "code") {
            await apiRequest(`/api/tasks/${task.id}/submissions/code`, {
              method: "POST",
              body: JSON.stringify({
                requirementId: req.id,
                submittedByMemberId: state.selectedActorId,
                title: fd.get("title"),
                codeLanguage: fd.get("codeLanguage"),
                codeContent: fd.get("codeContent"),
                promoteToReview: fd.get("promoteToReview") === "on"
              })
            });
            showToast("Code snippet attached.", "success");
          } else {
            await apiRequest(`/api/tasks/${task.id}/submissions/text`, {
              method: "POST",
              body: JSON.stringify({
                requirementId: req.id,
                submittedByMemberId: state.selectedActorId,
                textContent: fd.get("textContent"),
                promoteToReview: fd.get("promoteToReview") === "on"
              })
            });
            showToast("Note attached.", "success");
          }

          closeModal();
          await loadTasksForSelectedGroup(task.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    });
  }

  function openApprovalModal(task, req) {
    openModal(`Sign-off — ${req.title}`, `
      <p class="muted-text">${escapeHtml(req.ruleDescription)}</p>
      <form id="approvalForm" class="form-stack">
        <label class="field-label">Sign-off comment
          <textarea name="notes" class="textarea-input" placeholder="Approval rationale or review summary..."></textarea>
        </label>
        <label class="checkbox-row">
          <input type="checkbox" name="signOffDirectly" checked />
          Record immediate verified sign-off (if current member has required role)
        </label>
        <div class="modal-footer">
          <button type="button" class="btn btn-secondary" data-cancel-modal>Cancel</button>
          <button type="submit" class="btn btn-primary">Submit sign-off</button>
        </div>
      </form>
    `, (root) => {
      root.querySelector("[data-cancel-modal]").addEventListener("click", closeModal);
      root.querySelector("#approvalForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const fd = new FormData(e.target);
        try {
          await apiRequest(`/api/tasks/${task.id}/submissions/approval`, {
            method: "POST",
            body: JSON.stringify({
              requirementId: req.id,
              memberId: state.selectedActorId,
              notes: fd.get("notes"),
              signOffDirectly: fd.get("signOffDirectly") === "on"
            })
          });
          showToast("Sign-off recorded.", "success");
          closeModal();
          await loadTasksForSelectedGroup(task.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    });
  }

  function renderDocxBlocksHtml(docxPreview, annotations = []) {
    const blocks = docxPreview?.blocks || [];
    if (blocks.length === 0) {
      return `<p class="muted-text">No readable text blocks found in this document.</p>`;
    }
    let anchorIndex = 0;
    return blocks.map((b) => {
      if (b.blockType === "heading") {
        const tag = `h${Math.min(4, Math.max(1, b.headingLevel || 2))}`;
        const index = anchorIndex++;
        return `<${tag} data-block-idx="${index}">${applyTextHighlights(b.text, annotations, index)}</${tag}>`;
      }
      if (b.blockType === "table" && Array.isArray(b.rows)) {
        return `<table class="docx-table"><tbody>${b.rows.map((r) => `<tr>${r.map((c) => {
          const index = anchorIndex++;
          return `<td data-block-idx="${index}">${applyTextHighlights(c, annotations, index)}</td>`;
        }).join("")}</tr>`).join("")}</tbody></table>`;
      }
      const index = anchorIndex++;
      return `<p data-block-idx="${index}">${applyTextHighlights(b.text, annotations, index)}</p>`;
    }).join("");
  }

  function renderPdfPagesHtml(pdfPreview, annotations = []) {
    const pages = pdfPreview?.pages || [];
    if (pages.length === 0) {
      return `<div class="pdf-page-card"><p class="muted-text">No extractable text layer found. Switch to Original PDF view to read scanned/vector pages.</p></div>`;
    }
    return pages.map((page) => {
      const pageIndex = Math.max(0, Number(page.pageNumber) - 1);
      return `
      <div class="pdf-page-card" data-block-idx="${pageIndex}">
        <div class="pdf-page-label">Page ${page.pageNumber} of ${pdfPreview.pageCount}</div>
        <p class="pdf-page-text">${applyTextHighlights(page.text, annotations, pageIndex)}</p>
      </div>
    `;
    }).join("");
  }

  function renderCodeLinesHtml(text) {
    const lines = String(text ?? "").replace(/\r\n/g, "\n").split("\n");
    const bracketState = { stack: [], nextId: 0 };
    return lines.map((line, idx) => `
      <div class="code-line">
        <span class="line-num">${idx + 1}</span>
        <span class="line-code">${renderVsCodeLineContent(line, bracketState)}</span>
      </div>
    `).join("");
  }

  /** Renders clean diff hunks with subtle separators instead of raw @@ -0,0 +1,121 @@ headers. */
  function renderDiffLinesHtml(oldText, newText) {
    const rows = computeLineDiff(oldText, newText)
      .filter((row) => !/^@@\s*-\d+(?:,\d+)?\s*\+\d+(?:,\d+)?\s*@@/.test(row.text));

    const changedIndices = new Set();
    rows.forEach((r, idx) => {
      if (r.type !== "ctx") {
        for (let k = Math.max(0, idx - 3); k <= Math.min(rows.length - 1, idx + 3); k++) {
          changedIndices.add(k);
        }
      }
    });

    const bracketState = { stack: [], nextId: 0 };
    const htmlParts = [];
    let skipped = false;

    rows.forEach((row, idx) => {
      if (changedIndices.size > 0 && !changedIndices.has(idx)) {
        if (!skipped) {
          htmlParts.push(`<div class="diff-separator">··· unchanged lines ···</div>`);
          skipped = true;
        }
        return;
      }
      skipped = false;

      const cls = row.type === "add" ? "diff-add" : row.type === "del" ? "diff-del" : "diff-ctx";
      const sign = row.type === "add" ? "+" : row.type === "del" ? "-" : " ";
      htmlParts.push(`
        <div class="diff-line ${cls}">
          <span class="line-num">${row.oldNum ?? ""}</span>
          <span class="line-num">${row.newNum ?? ""}</span>
          <span class="diff-sign">${sign}</span>
          <span class="line-code">${renderVsCodeLineContent(row.text, bracketState)}</span>
        </div>
      `);
    });

    return htmlParts.join("");
  }

  /**
   * Wraps matching annotation excerpts inside .line-code spans without disturbing
   * Indent Rainbow guides, syntax tokens, or Bracket Pair Colorization spans.
   */
  function applyCodeTextHighlights(codeBox, annotations) {
    if (!codeBox || !Array.isArray(annotations) || annotations.length === 0) return;

    const lineEls = Array.from(codeBox.querySelectorAll(".code-line .line-code, .diff-line:not(.diff-del) .line-code"));
    if (lineEls.length === 0) return;

    const segments = [];
    let fullText = "";

    lineEls.forEach((lineEl, lineIdx) => {
      if (lineIdx > 0) fullText += "\n";
      const walker = document.createTreeWalker(lineEl, NodeFilter.SHOW_TEXT);
      let textNode;
      while ((textNode = walker.nextNode())) {
        const val = textNode.nodeValue || "";
        if (!val.length) continue;
        const start = fullText.length;
        fullText += val;
        segments.push({ node: textNode, start, end: fullText.length });
      }
    });

    if (!fullText.length || segments.length === 0) return;

    const ranges = [];
    const overlaps = (start, end) => ranges.some((r) => start < r.end && end > r.start);

    annotations.forEach((ann) => {
      const needle = (ann.selectedText || "").replace(/\r\n/g, "\n");
      if (!needle.trim()) return;

      let idx = -1;
      if (Number.isInteger(ann.startLine) && Number.isInteger(ann.startCol) &&
          Number.isInteger(ann.endLine) && Number.isInteger(ann.endCol)) {
        const visibleLines = Array.from(codeBox.querySelectorAll(".code-line .line-code"));
        if (visibleLines.length === lineEls.length &&
            ann.startLine >= 1 && ann.endLine >= ann.startLine &&
            ann.endLine <= visibleLines.length) {
          const startLineIndex = ann.startLine - 1;
          const endLineIndex = ann.endLine - 1;
          const startOffset = visibleLines.slice(0, startLineIndex)
            .reduce((total, line) => total + line.textContent.length + 1, 0) + ann.startCol;
          const endOffset = visibleLines.slice(0, endLineIndex)
            .reduce((total, line) => total + line.textContent.length + 1, 0) + ann.endCol;
          if (endOffset > startOffset && fullText.slice(startOffset, endOffset) === needle) idx = startOffset;
        }
      }
      if (idx < 0) idx = fullText.indexOf(needle);
      let matchLen = needle.length;
      if (idx === -1) {
        idx = fullText.toLowerCase().indexOf(needle.toLowerCase());
      }
      if (idx === -1) return;

      while (idx !== -1 && overlaps(idx, idx + matchLen)) {
        idx = fullText.indexOf(needle, idx + 1);
      }
      if (idx !== -1 && !overlaps(idx, idx + matchLen)) {
        ranges.push({ start: idx, end: idx + matchLen, ann });
      }
    });

    if (ranges.length === 0) return;

    const ops = [];
    ranges.forEach((r) => {
      segments.forEach((seg) => {
        if (seg.end <= r.start || seg.start >= r.end) return;
        const localStart = Math.max(0, r.start - seg.start);
        const localEnd = Math.min(seg.end - seg.start, r.end - seg.start);
        if (localEnd > localStart) {
          ops.push({ node: seg.node, start: localStart, end: localEnd, ann: r.ann });
        }
      });
    });

    // Split from end to start so earlier node offsets stay valid
    for (let i = ops.length - 1; i >= 0; i--) {
      const op = ops[i];
      let target = op.node;
      if (op.end < target.nodeValue.length) {
        target.splitText(op.end);
      }
      if (op.start > 0) {
        target = target.splitText(op.start);
      }
      const mark = document.createElement("mark");
      mark.className = "doc-highlight";
      mark.style.setProperty("--annotation-color", op.ann.highlightColor || "#f59e0b");
      mark.dataset.annId = String(op.ann.id || "");
      if (op.ann.commentBody) mark.title = op.ann.commentBody;
      target.parentNode.insertBefore(mark, target);
      mark.appendChild(target);
    }
  }

  /** Shared controller for VS Code viewer controls (Diff/Full, Wrap Lines, Line Numbers, Prettier Format). */
  function attachCodeViewerBehavior(toolbarRoot, codeBox, options) {
    const {
      originalText,
      previousText = null,
      langKey = "txt",
      getAnnotations = null
    } = options;

    let currentText = originalText ?? "";
    let isFormatted = false;
    let isDiffMode = typeof previousText === "string" && previousText.length > 0;
    let isWrapped = true;
    let showLineNums = true;

    codeBox.classList.add("doc-selectable-pane");

    const applyClasses = () => {
      codeBox.classList.toggle("code-wrap", isWrapped);
      codeBox.classList.toggle("hide-line-nums", !showLineNums);
    };

    const render = () => {
      applyClasses();
      if (isDiffMode && typeof previousText === "string" && previousText.length > 0) {
        codeBox.innerHTML = renderDiffLinesHtml(previousText, currentText);
      } else {
        codeBox.innerHTML = renderCodeLinesHtml(currentText);
      }
      wireBracketHover(codeBox);
      if (typeof getAnnotations === "function") {
        applyCodeTextHighlights(codeBox, getAnnotations());
      }
    };

    render();

    const btnDiff = toolbarRoot.querySelector("[data-code-action='diff']");
    const btnFull = toolbarRoot.querySelector("[data-code-action='full']");
    const btnWrap = toolbarRoot.querySelector("[data-code-action='wrap']");
    const btnNums = toolbarRoot.querySelector("[data-code-action='nums']");
    const btnFormat = toolbarRoot.querySelector("[data-code-action='format']");

    if (btnDiff && btnFull) {
      btnDiff.addEventListener("click", () => {
        isDiffMode = true;
        btnDiff.className = "btn btn-primary btn-xs";
        btnFull.className = "btn btn-secondary btn-xs";
        render();
      });
      btnFull.addEventListener("click", () => {
        isDiffMode = false;
        btnFull.className = "btn btn-primary btn-xs";
        btnDiff.className = "btn btn-secondary btn-xs";
        render();
      });
    }

    if (btnWrap) {
      btnWrap.addEventListener("click", () => {
        isWrapped = !isWrapped;
        btnWrap.className = isWrapped ? "btn btn-primary btn-xs" : "btn btn-secondary btn-xs";
        applyClasses();
      });
    }

    if (btnNums) {
      btnNums.addEventListener("click", () => {
        showLineNums = !showLineNums;
        btnNums.className = showLineNums ? "btn btn-primary btn-xs" : "btn btn-secondary btn-xs";
        applyClasses();
      });
    }

    if (btnFormat) {
      btnFormat.addEventListener("click", () => {
        isFormatted = !isFormatted;
        currentText = isFormatted ? formatCodePrettier(originalText, langKey) : (originalText ?? "");
        btnFormat.className = isFormatted ? "btn btn-primary btn-xs" : "btn btn-secondary btn-xs";
        btnFormat.textContent = isFormatted ? "Formatted" : "Format Code";
        if (isDiffMode && btnFull && btnDiff) {
          isDiffMode = false;
          btnFull.className = "btn btn-primary btn-xs";
          btnDiff.className = "btn btn-secondary btn-xs";
        }
        render();
      });
    }

    return { refreshHighlights: render };
  }

  function buildCodeToolbarHtml(langLabel, hasDiff) {
    const diffBtns = hasDiff ? `
      <button data-code-action="diff" class="btn btn-primary btn-xs" type="button">Changes</button>
      <button data-code-action="full" class="btn btn-secondary btn-xs" type="button">Full File</button>
    ` : "";

    return `
      <div class="inline-actions">
        ${diffBtns}
        <button data-code-action="wrap" class="btn btn-primary btn-xs" type="button">Wrap Lines</button>
        <button data-code-action="nums" class="btn btn-primary btn-xs" type="button">Line Numbers</button>
        <button data-code-action="format" class="btn btn-secondary btn-xs" type="button">Format Code</button>
      </div>
      <span class="proof-inline-badge">${escapeHtml(langLabel)}</span>
    `;
  }

  // --- Split-Layout In-App Proof Submission Review Modal ---

  async function openInspectProofModal(task, submission) {
    openModal("Proof submission", `<p class="muted-text">Loading proof viewer...</p>`, null, "split");

    try {
      const data = await apiRequest(`/api/proofs/${submission.id}/inspect`);
      let annotations = Array.isArray(data.annotations) ? data.annotations : [];
      let selectedHighlightColor = HIGHLIGHT_PALETTE[0].hex;
      let currentFileId = String(submission.id);

      const titleText = data.title || data.originalFileName || data.externalUrl || "Proof submission";
      const fileSubtitle = data.originalFileName && data.title && data.title !== data.originalFileName
        ? data.originalFileName
        : null;
      const fileExt = data.codeLanguageDisplayName
        ? data.codeLanguageDisplayName
        : (data.originalFileName && data.originalFileName.includes(".")
          ? data.originalFileName.split(".").pop().toUpperCase()
          : formatLabel(data.artifactType || data.kind));
      const sizeChip = data.fileSizeBytes ? `<span>${escapeHtml(formatBytes(data.fileSizeBytes))}</span>` : "";

      const supportsDocHighlighting = ["pdf", "docx", "code", "text", "zip"].includes(data.previewKind);

      const getHighlightMetaHint = () => {
        if (data.previewKind === "pdf") {
          return `
            <div class="inline-actions">
              <span class="meta-text">Original PDF + formatted highlight view</span>
              <a class="btn btn-secondary btn-xs" href="${escapeHtml(data.contentUrl)}" target="_blank" rel="noopener">Open Original PDF</a>
            </div>
          `;
        }
        if (data.previewKind === "docx") {
          return `<span class="meta-text">${data.docxPreview?.paragraphCount || 0} paragraphs · ${data.docxPreview?.tableCount || 0} tables</span>`;
        }
        return `<span class="meta-text">Select text below to highlight</span>`;
      };

      const buildHighlightBarHtml = () => {
        return `
          <div class="highlight-toolbar">
            <div class="highlight-swatches">
              <span class="meta-text">Highlight:</span>
              <div class="highlight-palette-control">
                <button type="button" id="btnHighlightPalette" class="highlight-palette-trigger" aria-expanded="false" aria-controls="highlightPaletteMenu">
                  <span id="selectedHighlightColorPreview" class="highlight-color-preview" style="--annotation-color:${selectedHighlightColor}"></span>
                  <span id="selectedHighlightColorName">Amber</span><span aria-hidden="true">▾</span>
                </button>
                <div id="highlightPaletteMenu" class="highlight-palette-menu hidden" role="group" aria-label="Highlight color">
                  ${HIGHLIGHT_PALETTE.map((color) => `
                    <button type="button" class="highlight-palette-option" data-hl-color="${color.hex}" data-hl-name="${color.name}">
                      <span class="highlight-color-preview" style="--annotation-color:${color.hex}"></span>${color.name}
                    </button>
                  `).join("")}
                </div>
              </div>
              <button type="button" id="btnHighlightSelection" class="btn btn-secondary btn-xs">Highlight Selection</button>
            </div>
            ${getHighlightMetaHint()}
          </div>
          <div id="hlAnchorPopover" class="highlight-anchor-popover hidden">
            <div class="section-top-row">
              <span class="meta-text">Highlight <strong id="hlExcerptPreview"></strong></span>
              <button type="button" id="btnCancelHighlight" class="btn-ghost btn-xs">Dismiss</button>
            </div>
            <div class="proof-comment-composer">
              <input id="hlCommentInput" class="text-input" type="text" placeholder="Optional comment (or press Highlight to save now)..." />
              <button type="button" id="btnSaveHighlight" class="btn btn-primary btn-xs">Highlight</button>
            </div>
          </div>
        `;
      };

      let viewerHtml = "";
      let toolbarHtml = "";

      if (data.previewKind === "pdf") {
        viewerHtml = `<div id="docViewerSurface"></div>`;
      } else if (data.previewKind === "docx") {
        viewerHtml = `<div id="docViewerSurface"></div>`;
      } else if (data.previewKind === "zip") {
        const entries = data.zipEntries || [];
        const fileEntries = entries.filter((item) => !item.isDirectory);
        const folderEntries = entries.filter((item) => item.isDirectory);
        toolbarHtml = `
          <span class="proof-inline-badge">Directory / Archive Explorer</span>
          <span class="meta-text">${fileEntries.length} file(s)${folderEntries.length ? ` · ${folderEntries.length} folder(s)` : ""} · read-only</span>
        `;
        let firstFileAssigned = false;
        const treeHtml = entries.length === 0
          ? `<p class="muted-text" style="padding: 8px;">Archive is empty.</p>`
          : entries.map((entry) => {
              const entryPath = entry.path || entry.fullPath;
              const entryBytes = entry.sizeBytes ?? entry.uncompressedBytes ?? 0;
              const indentPx = 8 + (entry.depth || 0) * 14;
              if (entry.isDirectory) {
                return `
                  <button type="button" class="zip-folder-btn" style="padding-left: ${indentPx}px;" data-zip-folder="${escapeHtml(entryPath)}" aria-expanded="true">
                    <span class="zip-folder-label">
                      <span class="zip-folder-chevron">▾</span>
                      <span>${escapeHtml(entry.name)}/</span>
                    </span>
                    <span class="meta-text">${escapeHtml(formatBytes(entryBytes))}</span>
                  </button>
                `;
              }
              const activeClass = !firstFileAssigned ? "active" : "";
              firstFileAssigned = true;
              const kindBadge = entry.languageDisplayName || (entry.previewKind !== "binary" ? entry.previewKind.toUpperCase() : "BIN");
              return `
                <button type="button" class="zip-entry-btn ${activeClass}" style="padding-left: ${indentPx}px;" data-zip-path="${escapeHtml(entryPath)}" data-zip-parent="${escapeHtml(entry.directory || "")}">
                  <span class="zip-entry-name">${escapeHtml(entry.name)}</span>
                  <span class="zip-entry-sub">
                    <span class="zip-entry-lang">${escapeHtml(kindBadge)}</span>
                    <span>${escapeHtml(formatBytes(entryBytes))}</span>
                  </span>
                </button>
              `;
            }).join("");
        viewerHtml = `
          <div class="zip-explorer">
            <div class="zip-tree" id="zipEntryTree">${treeHtml}</div>
            <div class="zip-entry-preview" id="zipEntryPreview">
              <div class="docx-viewer"><p class="muted-text">Select a file from the archive to inspect it inline.</p></div>
            </div>
          </div>
        `;
      } else if (data.previewKind === "image") {
        toolbarHtml = `
          <span class="proof-inline-badge">Image Preview</span>
          <button id="btnToggleZoom" class="btn btn-secondary btn-xs" type="button">100% Zoom</button>
        `;
        viewerHtml = `
          <div class="image-viewer-frame">
            <img id="inspectImage" class="img-fit" src="${escapeHtml(data.contentUrl)}" alt="${escapeHtml(titleText)}" />
          </div>
        `;
      } else if (data.previewKind === "link") {
        const meta = data.linkMeta || {};
        const openLabel = meta.platform === "GitHub Repository / PR" ? "Open on GitHub" : "Open in New Tab";
        const githubMeta = meta.ownerRepo
          ? `<p class="meta-text">Repository: <strong>${escapeHtml(meta.ownerRepo)}</strong> · ${escapeHtml(meta.linkType || "Link")}</p>`
          : "";
        const embedHtml = meta.embedUrl
          ? `<iframe class="pdf-viewer" src="${escapeHtml(meta.embedUrl)}" title="Google Apps Preview"></iframe>`
          : "";
        toolbarHtml = `<span class="proof-inline-badge">${escapeHtml(meta.platform || "External Link")}</span>`;
        viewerHtml = `
          <div class="link-preview-card">
            <div class="section-top-row">
              <strong>${escapeHtml(titleText)}</strong>
              <a class="btn btn-primary btn-xs" href="${escapeHtml(data.externalUrl)}" target="_blank" rel="noopener">${escapeHtml(openLabel)}</a>
            </div>
            <p class="proof-evidence-link" style="margin: 6px 0;">${escapeHtml(data.externalUrl)}</p>
            ${githubMeta}
          </div>
          ${embedHtml}
        `;
      } else if (data.previewKind === "code") {
        const langBadge = data.codeLanguageDisplayName || getLanguageDisplayName(data.codeLanguage);
        const hasDiff = typeof data.previousContentText === "string" && data.previousContentText.length > 0;
        toolbarHtml = buildCodeToolbarHtml(langBadge, hasDiff);
        viewerHtml = `<div id="codeViewerContainer" class="code-viewer"></div>`;
      } else if (data.previewKind === "text") {
        toolbarHtml = `<span class="proof-inline-badge">Written Note</span>`;
        viewerHtml = `<div id="docViewerSurface"></div>`;
      } else {
        toolbarHtml = `<span class="proof-inline-badge">${escapeHtml(fileExt)}</span>`;
        viewerHtml = `
          <div class="docx-viewer">
            <p class="muted-text">Inline document rendering is unavailable for this binary file format (${escapeHtml(fileExt)}).</p>
          </div>
        `;
      }

      const contributorMessage = (data.previewKind === "code" || data.previewKind === "text")
        ? (data.artifactType === "CodeSnippet" ? "Submitted inline code snippet for review." : (data.textContent || ""))
        : (data.textContent || "");

      const messageHtml = contributorMessage && contributorMessage.trim()
        ? `<p class="proof-message-text">${escapeHtml(contributorMessage)}</p>`
        : `<p class="muted-text">No message added by contributor.</p>`;

      const statusClass = data.verificationStatus === "Verified"
        ? "verified"
        : data.verificationStatus === "Rejected"
          ? "rejected"
          : "pending";

      el.modalTitle.textContent = "Proof submission";
      el.modalBody.innerHTML = `
        <div class="proof-split-layout">
          <!-- Left Column (~62%): Inline Proof Viewer -->
          <div class="proof-viewer-pane">
            <div class="proof-viewer-toolbar-stack">
              ${toolbarHtml ? `<div class="proof-viewer-toolbar" id="mainViewerToolbar">${toolbarHtml}</div>` : ""}
              ${supportsDocHighlighting ? buildHighlightBarHtml() : ""}
            </div>
            ${viewerHtml}
          </div>

          <!-- Right Column (~38%): Contributor, Proof Name, Message, Pop-Up Comments & Decision Bar -->
          <div class="proof-meta-pane">
            <div class="proof-meta-stack">
              <div class="proof-contributor-line">
                Submitted by <strong>${escapeHtml(data.submittedByName)}</strong>
              </div>

              <div>
                <h3 class="proof-title-heading">${escapeHtml(titleText)}</h3>
                ${fileSubtitle ? `<div class="meta-text" style="margin-top: 2px; word-break: break-all;">${escapeHtml(fileSubtitle)}</div>` : ""}
                <div class="proof-meta-chips" style="margin-top: 6px;">
                  <span class="req-state ${statusClass}">${escapeHtml(formatLabel(data.verificationStatus))}</span>
                  <span>${escapeHtml(fileExt)}</span>
                  ${sizeChip}
                  <span>${escapeHtml(formatDateTime(data.submittedAtUtc))}</span>
                </div>
              </div>

              <div class="proof-message-box">
                <span class="proof-message-label">Contributor message</span>
                ${messageHtml}
              </div>

              <!-- Pop-Up Comments & Highlights Feed Directly Beneath Contributor Message -->
              <div class="proof-comments-section">
                <div class="section-top-row">
                  <span class="proof-message-label" style="margin-bottom: 0;">Comments &amp; highlights</span>
                  <span id="commentsCountBadge" class="meta-text">${annotations.length}</span>
                </div>
                <form id="quickCommentForm" class="proof-comment-composer">
                  <input id="quickCommentInput" class="text-input" type="text" placeholder="Add a comment on this proof..." required />
                  <button class="btn btn-secondary btn-xs" type="submit">Comment</button>
                </form>
                <div id="proofCommentsFeed" class="proof-comments-feed"></div>
              </div>
            </div>

            <div class="inspect-decision-bar">
              <label class="field-label">Verification / revision note
                <textarea id="inspectReviewNote" class="textarea-input" style="min-height: 68px;" placeholder="Add feedback (required when requesting changes)...">${escapeHtml(data.verificationNotes || "")}</textarea>
              </label>
              <div class="inspect-decision-actions">
                <button type="button" class="btn btn-secondary" id="btnCloseInspect">Close</button>
                <button type="button" class="btn btn-danger-tinted" id="btnInspectReject">Request Changes</button>
                <button type="button" class="btn btn-success" id="btnInspectApprove">Approve &amp; Verify</button>
              </div>
            </div>
          </div>
        </div>
      `;

      // --- Render & Sync Comments + Highlights Feed ---
      const commentsFeed = el.modalBody.querySelector("#proofCommentsFeed");
      const commentsCountBadge = el.modalBody.querySelector("#commentsCountBadge");
      const docSurface = el.modalBody.querySelector("#docViewerSurface");
      const viewerPane = el.modalBody.querySelector(".proof-viewer-pane");
      let mainCodeController = null;
      let zipCodeController = null;
      let currentZipEntry = null;
      const getCurrentFileAnnotations = () => annotations.filter((annotation) =>
        !annotation.fileId
          ? currentFileId === String(submission.id)
          : annotation.fileId === currentFileId);

      const renderDocSurface = () => {
        const fileAnnotations = getCurrentFileAnnotations();
        if (data.previewKind === "code" && mainCodeController) {
          mainCodeController.refreshHighlights();
          return;
        }
        if (data.previewKind === "zip" && currentZipEntry) {
          const zipPreviewEl = el.modalBody.querySelector("#zipEntryPreview");
          if (currentZipEntry.previewKind === "code" && zipCodeController) {
            zipCodeController.refreshHighlights();
          } else if (zipPreviewEl && currentZipEntry.previewKind === "docx") {
            const pane = zipPreviewEl.querySelector(".docx-viewer");
            if (pane) pane.innerHTML = renderDocxBlocksHtml(currentZipEntry.docxPreview, fileAnnotations);
          } else if (zipPreviewEl && currentZipEntry.previewKind === "pdf" && currentZipEntry.pdfPreview?.pages?.length) {
            const pane = zipPreviewEl.querySelector(".pdf-pages-viewer");
            if (pane) pane.innerHTML = renderPdfPagesHtml(currentZipEntry.pdfPreview, fileAnnotations);
          }
          return;
        }
        if (!docSurface) return;
        if (data.previewKind === "pdf") {
          if (!docSurface.querySelector(".pdf-side-by-side")) {
            docSurface.innerHTML = `
              <div class="pdf-side-by-side">
                <section class="pdf-original-pane" aria-label="Original PDF">
                  <div class="pdf-pane-heading">Original PDF</div>
                  <div class="pdf-original-frame">
                    <iframe class="pdf-viewer" src="${escapeHtml(data.contentUrl)}" title="${escapeHtml(titleText)}"></iframe>
                    <div id="pdfOriginalHighlights" class="pdf-original-highlights" aria-label="Mirrored highlights"></div>
                  </div>
                </section>
                <section class="pdf-highlight-pane" aria-label="Formatted highlight view">
                  <div class="pdf-pane-heading">Formatted Highlight View</div>
                  <div id="pdfHighlightSurface" class="pdf-pages-viewer doc-selectable-pane"></div>
                  <p class="pdf-highlight-note">Highlights are mirrored from the selectable PDF text layer.</p>
                </section>
              </div>
            `;
          }
          const highlightSurface = docSurface.querySelector("#pdfHighlightSurface");
          highlightSurface.innerHTML = renderPdfPagesHtml(data.pdfPreview, fileAnnotations);
          const originalHighlights = docSurface.querySelector("#pdfOriginalHighlights");
          const pageCount = Math.max(1, data.pdfPreview?.pages?.length || 1);
          originalHighlights.innerHTML = fileAnnotations.flatMap((annotation) => {
            if (!annotation.boundingRectsJson) return [];
            try {
              const rects = JSON.parse(annotation.boundingRectsJson);
              if (!Array.isArray(rects)) return [];
              const pageIndex = Math.max(0, Number(annotation.pageOrBlockIndex) || 0);
              return rects.map((rect) => {
                const x = Math.max(0, Math.min(1, Number(rect.x) || 0));
                const y = Math.max(0, Math.min(1, Number(rect.y) || 0));
                const width = Math.max(0.01, Math.min(1 - x, Number(rect.width) || 0));
                const height = Math.max(0.01, Math.min(1 - y, Number(rect.height) || 0));
                const style = `--annotation-color:${escapeHtml(annotation.highlightColor || "#f59e0b")};left:${(x * 100).toFixed(3)}%;top:${(((pageIndex + y) / pageCount) * 100).toFixed(3)}%;width:${(width * 100).toFixed(3)}%;height:${((height / pageCount) * 100).toFixed(3)}%`;
                return `<button type="button" class="pdf-original-highlight" data-ann-id="${escapeHtml(annotation.id)}" style="${style}" aria-label="Open highlight thread: ${escapeHtml(annotation.selectedText || "PDF highlight")}"></button>`;
              });
            } catch (error) {
              console.warn("Ignoring malformed PDF highlight geometry.", error);
              return [];
            }
          }).join("");
        } else if (data.previewKind === "docx") {
          docSurface.innerHTML = `<div class="docx-viewer doc-selectable-pane">${renderDocxBlocksHtml(data.docxPreview, fileAnnotations)}</div>`;
        } else if (data.previewKind === "text") {
          docSurface.innerHTML = `<div class="docx-viewer doc-selectable-pane"><p data-block-idx="0">${applyTextHighlights(data.contentText || data.textContent || "", fileAnnotations, 0)}</p></div>`;
        }
      };

      const renderCommentsFeed = (highlightNewId = null) => {
        const visibleAnnotations = getCurrentFileAnnotations();
        commentsCountBadge.textContent = String(visibleAnnotations.length);
        if (visibleAnnotations.length === 0) {
          commentsFeed.innerHTML = supportsDocHighlighting
            ? `<p class="muted-text">Drag across any text or code on the left to highlight &amp; comment, or type a note above.</p>`
            : `<p class="muted-text">No comments yet.</p>`;
          return;
        }

        commentsFeed.innerHTML = visibleAnnotations.map((ann) => {
          const replyCount = Number(ann.replyCount || 0);
          const replyLabel = replyCount > 0 ? `${replyCount} ${replyCount === 1 ? "reply" : "replies"}` : "Reply in thread";
          return `
            <div class="proof-comment-card ${ann.id === highlightNewId ? "pulse" : ""}" style="--annotation-color:${escapeHtml(ann.highlightColor || "#f59e0b")}" data-feed-ann-id="${ann.id}" title="Click to open comment thread">
              <div class="proof-comment-head">
                <span><strong>${escapeHtml(ann.authorName)}</strong> · ${escapeHtml(formatDateTime(ann.createdAtUtc))}</span>
                <button type="button" class="btn-ghost btn-xs btn-danger-text" data-del-ann="${ann.id}">Remove</button>
              </div>
              ${ann.selectedText ? `<span class="proof-comment-excerpt" style="--annotation-color:${escapeHtml(ann.highlightColor || "#f59e0b")}">“${escapeHtml(ann.selectedText)}”</span>` : ""}
              ${ann.commentBody ? `<p class="proof-comment-body">${escapeHtml(ann.commentBody)}</p>` : ""}
              <div class="proof-comment-foot">
                <button type="button" class="thread-open-pill" data-open-thread="${ann.id}">${escapeHtml(replyLabel)}</button>
                ${ann.selectedText ? `<span class="meta-text">Anchored excerpt</span>` : ""}
              </div>
            </div>
          `;
        }).join("");

        commentsFeed.querySelectorAll("[data-feed-ann-id]").forEach((card) => {
          card.addEventListener("click", (ev) => {
            if (ev.target.closest("[data-del-ann]")) return;
            const annId = card.dataset.feedAnnId;
            const targetMark = viewerPane?.querySelector(`.doc-highlight[data-ann-id="${annId}"]`);
            if (targetMark) {
              targetMark.scrollIntoView({ behavior: "smooth", block: "center" });
              targetMark.classList.add("hl-pulse");
              setTimeout(() => targetMark.classList.remove("hl-pulse"), 1400);
            }
            const ann = visibleAnnotations.find((a) => a.id === annId);
            if (ann) {
              openCommentThreadDrawer({
                threadRootId: ann.id,
                threadKind: "annotation",
                task,
                submission,
                rootAuthor: ann.authorName,
                rootTimestamp: ann.createdAtUtc,
                rootTitle: `${ann.authorName} · ${ann.annotationKind === "highlight" ? "Highlight comment" : "Comment"}`,
                rootBody: ann.commentBody || "",
                rootExcerpt: ann.selectedText || "",
                rootColor: ann.highlightColor || "#f59e0b",
                onReplyCountChange: (nextCount) => {
                  ann.replyCount = nextCount;
                  renderCommentsFeed();
                }
              });
            }
          });
        });

        commentsFeed.querySelectorAll("[data-del-ann]").forEach((btn) => {
          btn.addEventListener("click", async () => {
            try {
              await apiRequest(`/api/proofs/${submission.id}/annotations/${btn.dataset.delAnn}`, { method: "DELETE" });
              annotations = annotations.filter((a) => a.id !== btn.dataset.delAnn);
              renderCommentsFeed();
              renderDocSurface();
            } catch (err) {
              showToast(err.message, "error");
            }
          });
        });
      };

      renderDocSurface();
      renderCommentsFeed();

      // Clicking a highlight inside the viewer scrolls to its comment card
      viewerPane?.addEventListener("click", (ev) => {
        const mark = ev.target.closest(".doc-highlight[data-ann-id], .pdf-original-highlight[data-ann-id]");
        if (!mark) return;
        const card = commentsFeed.querySelector(`[data-feed-ann-id="${mark.dataset.annId}"]`);
        if (!card) return;
        viewerPane.querySelector(`.doc-highlight[data-ann-id="${mark.dataset.annId}"]`)
          ?.scrollIntoView({ behavior: "smooth", block: "center" });
        card.scrollIntoView({ behavior: "smooth", block: "nearest" });
        card.classList.add("pulse");
        setTimeout(() => card.classList.remove("pulse"), 1400);
      });

      // Wire quick comment form
      el.modalBody.querySelector("#quickCommentForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const input = el.modalBody.querySelector("#quickCommentInput");
        const bodyText = input.value.trim();
        if (!bodyText) return;
        try {
          const created = await apiRequest(`/api/proofs/${submission.id}/annotations`, {
            method: "POST",
            body: JSON.stringify({
              authorMemberId: state.selectedActorId || null,
              annotationKind: "comment",
              fileId: currentFileId,
              fileType: data.previewKind,
              commentBody: bodyText
            })
          });
          input.value = "";
          annotations.unshift(created);
          renderCommentsFeed(created.id);
          await loadTaskDetailSilently(task.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });

      // Wire Document, PDF, Note & Code Highlighting Controls (auto-opens quick highlight bar on selection)
      if (supportsDocHighlighting) {
        let pendingSelection = null;
        const popover = el.modalBody.querySelector("#hlAnchorPopover");
        const excerptPreview = el.modalBody.querySelector("#hlExcerptPreview");
        const hlCommentInput = el.modalBody.querySelector("#hlCommentInput");
        const btnHighlightSelection = el.modalBody.querySelector("#btnHighlightSelection");

        const captureSelection = (focusInput = false) => {
          const sel = window.getSelection();
          const range = sel?.rangeCount ? sel.getRangeAt(0) : null;
          const selectedText = range ? range.toString().replace(/\r\n/g, "\n") : "";
          const anchorNode = range?.startContainer;
          const pane = anchorNode
            ? (anchorNode.nodeType === Node.ELEMENT_NODE ? anchorNode : anchorNode.parentElement)?.closest(".doc-selectable-pane")
            : null;
          if (!selectedText.trim() || !pane || !viewerPane?.contains(pane)) {
            return null;
          }

          const endNode = range.endContainer;
          const startElement = anchorNode.nodeType === Node.ELEMENT_NODE ? anchorNode : anchorNode.parentElement;
          const endElement = endNode.nodeType === Node.ELEMENT_NODE ? endNode : endNode.parentElement;
          const hostBlock = startElement?.closest("[data-block-idx]");
          const endBlock = endElement?.closest("[data-block-idx]");
          if (hostBlock && endBlock && hostBlock !== endBlock && data.previewKind !== "code") {
            showToast("Select text within one paragraph, table cell, or PDF page at a time.", "info");
            return null;
          }

          const textOffset = (container, node, offset) => {
            if (!container) return null;
            const partial = document.createRange();
            partial.selectNodeContents(container);
            partial.setEnd(node, offset);
            return partial.toString().length;
          };
          let startOffset = null;
          let endOffset = null;
          let startLine = null;
          let startCol = null;
          let endLine = null;
          let endCol = null;
          if (data.previewKind === "code") {
            const getLinePosition = (element, node, offset) => {
              const line = element?.closest(".code-line, .diff-line");
              const code = line?.querySelector(".line-code");
              if (!line || !code) return null;
              const lineIndex = Array.from(pane.querySelectorAll(".code-line, .diff-line")).indexOf(line);
              const lineNumbers = Array.from(line.querySelectorAll(".line-num"));
              const lineNumber = line.classList.contains("diff-line")
                ? Number(lineNumbers[lineNumbers.length - 1]?.textContent)
                : lineIndex + 1;
              if (!Number.isInteger(lineNumber) || lineNumber < 1) return null;
              return { line: lineNumber, col: textOffset(code, node, offset) };
            };
            const start = getLinePosition(startElement, range.startContainer, range.startOffset);
            const end = getLinePosition(endElement, range.endContainer, range.endOffset);
            if (start && end) {
              startLine = start.line;
              startCol = start.col;
              endLine = end.line;
              endCol = end.col;
            }
          } else if (hostBlock) {
            const selectionContainer = hostBlock.closest(".pdf-page-card")?.querySelector(".pdf-page-text") || hostBlock;
            startOffset = textOffset(selectionContainer, range.startContainer, range.startOffset);
            endOffset = textOffset(selectionContainer, range.endContainer, range.endOffset);
          }

          const blockIdx = hostBlock ? Number(hostBlock.dataset.blockIdx) : null;
          const pageCard = startElement?.closest(".pdf-page-card");
          let boundingRectsJson = null;
          if (pageCard && range) {
            const pageBounds = pageCard.getBoundingClientRect();
            if (pageBounds.width > 0 && pageBounds.height > 0) {
              const rectangles = Array.from(range.getClientRects()).map((rect) => ({
                x: Number(((rect.left - pageBounds.left) / pageBounds.width).toFixed(5)),
                y: Number(((rect.top - pageBounds.top) / pageBounds.height).toFixed(5)),
                width: Number((rect.width / pageBounds.width).toFixed(5)),
                height: Number((rect.height / pageBounds.height).toFixed(5))
              }));
              boundingRectsJson = JSON.stringify(rectangles);
            }
          }
          pendingSelection = {
            selectedText,
            blockIdx,
            startOffset,
            endOffset,
            startLine,
            startCol,
            endLine,
            endCol,
            boundingRectsJson
          };
          const excerpt = selectedText.trim();
          excerptPreview.textContent = excerpt.length > 70 ? `“${excerpt.slice(0, 70)}...”` : `“${excerpt}”`;
          popover.classList.remove("hidden");
          if (focusInput) {
            hlCommentInput.focus();
          }
          return pendingSelection;
        };

        const submitPendingHighlight = async () => {
          if (!pendingSelection && !captureSelection(false)) {
            showToast("Drag across text or code on the left first.", "info");
            return;
          }
          try {
            const created = await apiRequest(`/api/proofs/${submission.id}/annotations`, {
              method: "POST",
              body: JSON.stringify({
                authorMemberId: state.selectedActorId || null,
                annotationKind: "highlight",
                highlightColor: selectedHighlightColor,
                selectedText: pendingSelection.selectedText,
                pageOrBlockIndex: pendingSelection.blockIdx,
                fileId: currentFileId,
                fileType: currentZipEntry?.previewKind || data.previewKind,
                startOffset: pendingSelection.startOffset,
                endOffset: pendingSelection.endOffset,
                startLine: pendingSelection.startLine,
                startCol: pendingSelection.startCol,
                endLine: pendingSelection.endLine,
                endCol: pendingSelection.endCol,
                boundingRectsJson: pendingSelection.boundingRectsJson,
                commentBody: hlCommentInput.value.trim() || null
              })
            });
            pendingSelection = null;
            hlCommentInput.value = "";
            popover.classList.add("hidden");
            window.getSelection()?.removeAllRanges();
            annotations.unshift(created);
            renderDocSurface();
            renderCommentsFeed(created.id);
            await loadTaskDetailSilently(task.id);
          } catch (err) {
            showToast(err.message, "error");
          }
        };

        const paletteButton = el.modalBody.querySelector("#btnHighlightPalette");
        const paletteMenu = el.modalBody.querySelector("#highlightPaletteMenu");
        paletteButton.addEventListener("click", () => {
          const expanded = paletteButton.getAttribute("aria-expanded") === "true";
          paletteButton.setAttribute("aria-expanded", String(!expanded));
          paletteMenu.classList.toggle("hidden", expanded);
        });
        el.modalBody.querySelectorAll("[data-hl-color]").forEach((swatch) => {
          swatch.addEventListener("click", () => {
            selectedHighlightColor = swatch.dataset.hlColor;
            el.modalBody.querySelector("#selectedHighlightColorName").textContent = swatch.dataset.hlName;
            el.modalBody.querySelector("#selectedHighlightColorPreview").style.setProperty("--annotation-color", selectedHighlightColor);
            paletteMenu.classList.add("hidden");
            paletteButton.setAttribute("aria-expanded", "false");
            if (!pendingSelection) {
              captureSelection(false);
            }
          });
        });

        // Automatically surface the quick highlight bar as soon as text/code is selected
        viewerPane?.addEventListener("mouseup", () => {
          setTimeout(() => {
            if (!el.modalBody.isConnected) return;
            captureSelection(false);
          }, 10);
        });

        btnHighlightSelection?.addEventListener("click", () => {
          if (!captureSelection(true)) {
            showToast("Select text or code inside the left viewer first.", "info");
          }
        });

        el.modalBody.querySelector("#btnCancelHighlight").addEventListener("click", () => {
          pendingSelection = null;
          hlCommentInput.value = "";
          popover.classList.add("hidden");
          window.getSelection()?.removeAllRanges();
        });

        hlCommentInput.addEventListener("keydown", (e) => {
          if (e.key === "Enter") {
            e.preventDefault();
            submitPendingHighlight();
          }
        });

        el.modalBody.querySelector("#btnSaveHighlight").addEventListener("click", submitPendingHighlight);
      }

      // Wire Directory / ZIP archive entry browser (reads entries on demand without unzipping on disk)
      const zipTree = el.modalBody.querySelector("#zipEntryTree");
      const zipPreview = el.modalBody.querySelector("#zipEntryPreview");
      if (zipTree && zipPreview) {
        const collapsedFolders = new Set();
        const refreshFolderVisibility = () => {
          zipTree.querySelectorAll("[data-zip-folder], [data-zip-path]").forEach((node) => {
            const nodePath = node.dataset.zipFolder || node.dataset.zipPath || "";
            const isHidden = Array.from(collapsedFolders).some((folderPath) =>
              nodePath !== folderPath && nodePath.startsWith(`${folderPath}/`));
            node.classList.toggle("hidden", isHidden);
          });
        };

        zipTree.querySelectorAll("[data-zip-folder]").forEach((folderBtn) => {
          folderBtn.addEventListener("click", () => {
            const folderPath = folderBtn.dataset.zipFolder;
            const chevron = folderBtn.querySelector(".zip-folder-chevron");
            if (collapsedFolders.has(folderPath)) {
              collapsedFolders.delete(folderPath);
              folderBtn.setAttribute("aria-expanded", "true");
              if (chevron) chevron.textContent = "▾";
            } else {
              collapsedFolders.add(folderPath);
              folderBtn.setAttribute("aria-expanded", "false");
              if (chevron) chevron.textContent = "▸";
            }
            refreshFolderVisibility();
          });
        });

        const loadZipEntry = async (entryPath) => {
          currentZipEntry = null;
          zipCodeController = null;
          currentFileId = entryPath;
          zipPreview.innerHTML = `<div class="docx-viewer"><p class="muted-text">Loading ${escapeHtml(entryPath)}...</p></div>`;
          try {
            const entry = await apiRequest(`/api/proofs/${submission.id}/zip-entry?path=${encodeURIComponent(entryPath)}`);
            currentZipEntry = entry;
            const breadcrumbHtml = `
              <div class="zip-entry-breadcrumb">
                <strong>${escapeHtml(entry.fullPath)}</strong>
                <span>${escapeHtml(formatBytes(entry.uncompressedBytes))}</span>
              </div>
            `;

            if (entry.previewKind === "code") {
              const langBadge = entry.languageDisplayName || getLanguageDisplayName(entry.language);
              zipPreview.innerHTML = `
                ${breadcrumbHtml}
                <div class="proof-viewer-toolbar" id="zipCodeToolbar">${buildCodeToolbarHtml(langBadge, false)}</div>
                <div id="zipCodeViewer" class="code-viewer"></div>
              `;
              zipCodeController = attachCodeViewerBehavior(
                zipPreview.querySelector("#zipCodeToolbar"),
                zipPreview.querySelector("#zipCodeViewer"),
                {
                  originalText: entry.contentText,
                  langKey: entry.language || "txt",
                  getAnnotations: getCurrentFileAnnotations
                }
              );
            } else if (entry.previewKind === "docx") {
              zipPreview.innerHTML = `${breadcrumbHtml}<div class="docx-viewer doc-selectable-pane">${renderDocxBlocksHtml(entry.docxPreview, getCurrentFileAnnotations())}</div>`;
            } else if (entry.previewKind === "text") {
              zipPreview.innerHTML = `${breadcrumbHtml}<div class="docx-viewer doc-selectable-pane"><p data-block-idx="0">${applyTextHighlights(entry.contentText || "", getCurrentFileAnnotations(), 0)}</p></div>`;
            } else if (entry.previewKind === "image") {
              zipPreview.innerHTML = `${breadcrumbHtml}<div class="image-viewer-frame"><img class="img-fit" src="${escapeHtml(entry.contentUrl)}" alt="${escapeHtml(entry.name)}" /></div>`;
            } else if (entry.previewKind === "pdf") {
              zipPreview.innerHTML = entry.pdfPreview && entry.pdfPreview.pages?.length
                ? `${breadcrumbHtml}<div class="pdf-pages-viewer doc-selectable-pane">${renderPdfPagesHtml(entry.pdfPreview, getCurrentFileAnnotations())}</div>`
                : `${breadcrumbHtml}<object class="pdf-viewer" data="${escapeHtml(entry.contentUrl)}" type="application/pdf"><iframe class="pdf-viewer" src="${escapeHtml(entry.contentUrl)}" title="${escapeHtml(entry.name)}"></iframe></object>`;
            } else {
              zipPreview.innerHTML = `${breadcrumbHtml}<div class="docx-viewer"><p class="muted-text">Binary file inside archive (${escapeHtml(formatBytes(entry.uncompressedBytes))}).</p></div>`;
            }
            renderCommentsFeed();
          } catch (err) {
            zipPreview.innerHTML = `<div class="docx-viewer"><p class="muted-text">Failed to preview entry: ${escapeHtml(err.message)}</p></div>`;
          }
        };

        zipTree.querySelectorAll("[data-zip-path]").forEach((btn) => {
          btn.addEventListener("click", () => {
            zipTree.querySelectorAll("[data-zip-path]").forEach((b) => b.classList.remove("active"));
            btn.classList.add("active");
            loadZipEntry(btn.dataset.zipPath);
          });
        });

        const firstBtn = zipTree.querySelector("[data-zip-path]");
        if (firstBtn) {
          loadZipEntry(firstBtn.dataset.zipPath);
        }
      }

      // Wire image zoom toggle
      const zoomBtn = el.modalBody.querySelector("#btnToggleZoom");
      const imgEl = el.modalBody.querySelector("#inspectImage");
      if (zoomBtn && imgEl) {
        zoomBtn.addEventListener("click", () => {
          const isFit = imgEl.classList.contains("img-fit");
          imgEl.classList.toggle("img-fit", !isFit);
          imgEl.classList.toggle("img-actual", isFit);
          zoomBtn.textContent = isFit ? "Fit to Modal" : "100% Zoom";
        });
      }

      // Wire VS Code viewer + Prettier formatter + Indent Rainbow + Bracket Pair Colorization + Code Highlights
      const codeBox = el.modalBody.querySelector("#codeViewerContainer");
      const mainToolbar = el.modalBody.querySelector("#mainViewerToolbar");
      if (codeBox && mainToolbar) {
        mainCodeController = attachCodeViewerBehavior(mainToolbar, codeBox, {
          originalText: data.contentText,
          previousText: data.previousContentText,
          langKey: data.codeLanguage || "txt",
          getAnnotations: getCurrentFileAnnotations
        });
      }

      el.modalBody.querySelector("#btnCloseInspect").addEventListener("click", closeModal);

      el.modalBody.querySelector("#btnInspectApprove").addEventListener("click", async () => {
        const notes = el.modalBody.querySelector("#inspectReviewNote").value.trim() || "Approved & verified.";
        try {
          await apiRequest(`/api/tasks/${task.id}/submissions/${submission.id}/verify`, {
            method: "POST",
            body: JSON.stringify({ reviewerMemberId: state.selectedActorId || null, notes })
          });
          showToast("Proof approved & verified.", "success");
          closeModal();
          await loadTasksForSelectedGroup(task.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });

      el.modalBody.querySelector("#btnInspectReject").addEventListener("click", async () => {
        const notes = el.modalBody.querySelector("#inspectReviewNote").value.trim();
        if (!notes) {
          showToast("Please enter a brief revision note before requesting changes.", "error");
          return;
        }
        try {
          await apiRequest(`/api/tasks/${task.id}/submissions/${submission.id}/reject`, {
            method: "POST",
            body: JSON.stringify({ reviewerMemberId: state.selectedActorId || null, notes })
          });
          showToast("Changes requested.", "info");
          closeModal();
          await loadTasksForSelectedGroup(task.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    } catch (err) {
      el.modalBody.innerHTML = `<p class="muted-text">Could not load preview: ${escapeHtml(err.message)}</p>`;
    }
  }

  // --- Standard Group / Member / Task / Requirement Modals ---

  function openGroupModal(existingGroup = null) {
    const isEdit = Boolean(existingGroup);
    let pendingThumbFile = null;
    let removeExistingThumb = false;
    let thumbObjectUrl = null;
    const initialThumbUrl = resolveSpaceThumbnailUrl(existingGroup);

    openModal(isEdit ? "Edit project space cover" : "Create project space", `
      <form id="groupForm" class="form-stack">
        <div class="modal-attachment-box">
          <label class="field-label">Space cover photo (optional — .png, .jpg, .jpeg, .webp)
            <input id="groupThumbInput" type="file" class="text-input" accept=".png,.jpg,.jpeg,.webp,.gif" />
          </label>
          <div id="groupThumbPreviewRow" class="cover-thumb-preview ${initialThumbUrl ? "" : "hidden"}">
            <div style="display:flex;align-items:center;gap:10px;min-width:0;">
              <img id="groupThumbImg" src="${escapeHtml(initialThumbUrl || "")}" alt="Space cover preview" style="width:96px;height:54px;border-radius:8px;object-fit:cover;" />
              <span id="groupThumbMeta" class="meta-text">${initialThumbUrl ? "Current space cover photo" : ""}</span>
            </div>
            <button id="btnRemoveGroupThumb" type="button" class="btn btn-secondary btn-xs">Remove cover</button>
          </div>
        </div>
        <label class="field-label">Space name *
          <input name="name" class="text-input" required value="${escapeHtml(existingGroup?.name || "")}" placeholder="e.g., CS-401 Capstone Team Beta" />
        </label>
        <label class="field-label">Course code *
          <input name="courseCode" class="text-input" required value="${escapeHtml(existingGroup?.courseCode || "")}" placeholder="e.g., CS-401" />
        </label>
        <label class="field-label">Repository slug
          <input name="repositorySlug" class="text-input" value="${escapeHtml(existingGroup?.repositorySlug || "")}" placeholder="e.g., team-beta/gated-task" />
        </label>
        <label class="field-label">Description
          <textarea name="description" class="textarea-input">${escapeHtml(existingGroup?.description || "")}</textarea>
        </label>
        ${!isEdit ? `
          <label class="field-label">Initial lead name (optional)
            <input name="initialLeadName" class="text-input" placeholder="e.g., Alex Morgan" />
          </label>
          <label class="field-label">Initial lead email (optional)
            <input name="initialLeadEmail" type="email" class="text-input" placeholder="alex.morgan@university.edu" />
          </label>
        ` : ""}
        <div class="modal-footer">
          <button type="button" class="btn btn-secondary" data-cancel-modal>Cancel</button>
          <button type="submit" class="btn btn-primary">${isEdit ? "Save changes" : "Create space"}</button>
        </div>
      </form>
    `, (root) => {
      const thumbInput = root.querySelector("#groupThumbInput");
      const thumbRow = root.querySelector("#groupThumbPreviewRow");
      const thumbImg = root.querySelector("#groupThumbImg");
      const thumbMeta = root.querySelector("#groupThumbMeta");
      const btnRemoveThumb = root.querySelector("#btnRemoveGroupThumb");

      const syncThumbPreview = () => {
        if (thumbObjectUrl) {
          URL.revokeObjectURL(thumbObjectUrl);
          thumbObjectUrl = null;
        }
        if (pendingThumbFile) {
          thumbObjectUrl = URL.createObjectURL(pendingThumbFile);
          thumbImg.src = thumbObjectUrl;
          thumbMeta.textContent = `${pendingThumbFile.name} (${formatBytes(pendingThumbFile.size)})`;
          thumbRow.classList.remove("hidden");
        } else if (!removeExistingThumb && initialThumbUrl) {
          thumbImg.src = initialThumbUrl;
          thumbMeta.textContent = "Current space cover photo";
          thumbRow.classList.remove("hidden");
        } else {
          thumbImg.src = "";
          thumbMeta.textContent = "";
          thumbRow.classList.add("hidden");
        }
      };

      thumbInput.addEventListener("change", () => {
        const picked = thumbInput.files?.[0];
        if (!picked) return;
        const ext = picked.name.includes(".") ? picked.name.slice(picked.name.lastIndexOf(".")).toLowerCase() : "";
        if (![".png", ".jpg", ".jpeg", ".webp", ".gif"].includes(ext)) {
          showToast("Cover photo must be .png, .jpg, .jpeg, .webp, or .gif.", "error");
          thumbInput.value = "";
          return;
        }
        pendingThumbFile = picked;
        removeExistingThumb = false;
        syncThumbPreview();
      });

      btnRemoveThumb.addEventListener("click", () => {
        pendingThumbFile = null;
        thumbInput.value = "";
        if (initialThumbUrl) removeExistingThumb = true;
        syncThumbPreview();
      });

      root.querySelector("[data-cancel-modal]").addEventListener("click", closeModal);
      root.querySelector("#groupForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const body = Object.fromEntries(new FormData(e.target).entries());
        try {
          const savedGroup = isEdit
            ? await apiRequest(`/api/groups/${existingGroup.id}`, { method: "PUT", body: JSON.stringify(body) })
            : await apiRequest("/api/groups", { method: "POST", body: JSON.stringify(body) });

          if (removeExistingThumb) {
            await apiRequest(`/api/groups/${savedGroup.id}/thumbnail`, { method: "DELETE" });
          } else if (pendingThumbFile) {
            const fd = new FormData();
            fd.append("file", pendingThumbFile);
            await apiRequest(`/api/groups/${savedGroup.id}/thumbnail`, { method: "POST", body: fd });
          }

          showToast(isEdit ? "Space updated." : "Space created.", "success");
          closeModal();
          await loadGroups(savedGroup.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    });
  }

  function openAddMemberModal(group) {
    openModal(`Add member to ${group.name}`, `
      <form id="memberForm" class="form-stack">
        <label class="field-label">Full name *
          <input name="fullName" class="text-input" required placeholder="e.g., Taylor Kim" />
        </label>
        <label class="field-label">Email *
          <input name="email" type="email" class="text-input" required placeholder="taylor.kim@university.edu" />
        </label>
        <label class="field-label">Role *
          <select name="role" class="select-input">
            <option value="Contributor">Contributor</option>
            <option value="Developer">Developer</option>
            <option value="Reviewer">Reviewer</option>
            <option value="Lead">Lead</option>
          </select>
        </label>
        <div class="modal-footer">
          <button type="button" class="btn btn-secondary" data-cancel-modal>Cancel</button>
          <button type="submit" class="btn btn-primary">Add member</button>
        </div>
      </form>
    `, (root) => {
      root.querySelector("[data-cancel-modal]").addEventListener("click", closeModal);
      root.querySelector("#memberForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const body = Object.fromEntries(new FormData(e.target).entries());
        try {
          await apiRequest(`/api/groups/${group.id}/members`, { method: "POST", body: JSON.stringify(body) });
          showToast("Member added.", "success");
          closeModal();
          await loadGroups(group.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    });
  }

  /** Renders an inline preview for any uploaded image, PDF, DOCX, code file, or ZIP archive inside a modal host. */
  function renderInlineAttachmentViewer(hostBody, titleEl, data, onCloseFn, prefix = "att") {
    const metaLine = `${data.originalFileName || data.title} · ${formatBytes(data.fileSizeBytes)} · Added by ${data.submittedByName}`;
    let viewerHtml = "";

    if (data.previewKind === "image") {
      viewerHtml = `
        <div class="image-viewer-frame">
          <img class="img-fit" src="${escapeHtml(data.contentUrl)}" alt="${escapeHtml(data.originalFileName || data.title)}" />
        </div>
      `;
    } else if (data.previewKind === "pdf") {
      viewerHtml = data.pdfPreview && data.pdfPreview.pages?.length
        ? `<div class="pdf-pages-viewer">${renderPdfPagesHtml(data.pdfPreview, [])}</div>`
        : `<object class="pdf-viewer" data="${escapeHtml(data.contentUrl)}" type="application/pdf"><iframe class="pdf-viewer" src="${escapeHtml(data.contentUrl)}" title="${escapeHtml(data.originalFileName || data.title)}"></iframe></object>`;
    } else if (data.previewKind === "docx") {
      viewerHtml = `<div class="docx-viewer">${renderDocxBlocksHtml(data.docxPreview)}</div>`;
    } else if (data.previewKind === "code") {
      const langBadge = data.codeLanguageDisplayName || getLanguageDisplayName(data.codeLanguage);
      viewerHtml = `
        <div class="proof-viewer-toolbar" id="${prefix}CodeToolbar">${buildCodeToolbarHtml(langBadge, false)}</div>
        <div id="${prefix}CodeViewer" class="code-viewer"></div>
      `;
    } else if (data.previewKind === "zip") {
      const entries = data.zipEntries || [];
      const fileEntries = entries.filter((e) => !e.isDirectory);
      if (data.zipEntryUrlPrefix && fileEntries.length > 0) {
        const treeHtml = entries.map((entry) => {
          const entryPath = entry.fullPath || entry.path;
          const depth = Math.max(0, entryPath.split("/").filter(Boolean).length - 1);
          const indentPx = 10 + depth * 14;
          if (entry.isDirectory) {
            return `<div class="zip-folder-btn" style="padding-left:${indentPx}px;">▸ ${escapeHtml(entry.name)}/</div>`;
          }
          const badge = entry.languageDisplayName || (entry.previewKind !== "binary" ? entry.previewKind.toUpperCase() : "BIN");
          return `
            <button type="button" class="zip-entry-btn" style="padding-left:${indentPx}px;" data-inline-zip-path="${escapeHtml(entryPath)}">
              <span class="zip-entry-name">${escapeHtml(entry.name)}</span>
              <span class="zip-entry-sub"><span class="zip-entry-lang">${escapeHtml(badge)}</span><span>${escapeHtml(formatBytes(entry.sizeBytes ?? entry.uncompressedBytes))}</span></span>
            </button>
          `;
        }).join("");
        viewerHtml = `
          <div class="zip-explorer">
            <div class="zip-tree" id="${prefix}ZipTree">${treeHtml}</div>
            <div class="zip-entry-preview" id="${prefix}ZipPreview">
              <div class="docx-viewer"><p class="muted-text">Select a file inside the archive to inspect inline.</p></div>
            </div>
          </div>
        `;
      } else {
        viewerHtml = `
          <div class="docx-viewer">
            <p><strong>${escapeHtml(data.originalFileName)}</strong> · ${fileEntries.length} file(s) inside archive:</p>
            <ul style="margin: 8px 0 0; padding-left: 18px;">
              ${entries.slice(0, 60).map((e) => `<li>${escapeHtml(e.path || e.fullPath)} (${e.isDirectory ? "folder" : escapeHtml(formatBytes(e.sizeBytes ?? e.uncompressedBytes))})</li>`).join("")}
            </ul>
          </div>
        `;
      }
    } else {
      viewerHtml = `<div class="docx-viewer"><p class="muted-text">Inline preview unavailable for this file format.</p></div>`;
    }

    titleEl.textContent = data.title || data.originalFileName || "Attachment";
    hostBody.innerHTML = `
      <p class="muted-text" style="margin-bottom: 10px;">${escapeHtml(metaLine)}</p>
      ${viewerHtml}
      <div class="modal-footer" style="margin-top: 12px;">
        <button type="button" class="btn btn-secondary" data-close-viewer>Close</button>
      </div>
    `;
    hostBody.querySelector("[data-close-viewer]").addEventListener("click", onCloseFn);

    if (data.previewKind === "code") {
      attachCodeViewerBehavior(
        hostBody.querySelector(`#${prefix}CodeToolbar`),
        hostBody.querySelector(`#${prefix}CodeViewer`),
        { originalText: data.contentText, langKey: data.codeLanguage || "txt" }
      );
    }

    if (data.previewKind === "zip" && data.zipEntryUrlPrefix) {
      const tree = hostBody.querySelector(`#${prefix}ZipTree`);
      const previewPane = hostBody.querySelector(`#${prefix}ZipPreview`);
      const loadEntry = async (entryPath) => {
        if (!previewPane) return;
        previewPane.innerHTML = `<div class="docx-viewer"><p class="muted-text">Loading ${escapeHtml(entryPath)}...</p></div>`;
        try {
          const entry = await apiRequest(`${data.zipEntryUrlPrefix}/zip-entry?path=${encodeURIComponent(entryPath)}`);
          const crumb = `<div class="zip-entry-breadcrumb"><strong>${escapeHtml(entry.fullPath)}</strong><span>${escapeHtml(formatBytes(entry.uncompressedBytes))}</span></div>`;
          if (entry.previewKind === "code") {
            const langBadge = entry.languageDisplayName || getLanguageDisplayName(entry.language);
            previewPane.innerHTML = `${crumb}<div class="proof-viewer-toolbar" id="${prefix}ZipCodeToolbar">${buildCodeToolbarHtml(langBadge, false)}</div><div id="${prefix}ZipCodeViewer" class="code-viewer"></div>`;
            attachCodeViewerBehavior(
              previewPane.querySelector(`#${prefix}ZipCodeToolbar`),
              previewPane.querySelector(`#${prefix}ZipCodeViewer`),
              { originalText: entry.contentText, langKey: entry.language || "txt" }
            );
          } else if (entry.previewKind === "docx") {
            previewPane.innerHTML = `${crumb}<div class="docx-viewer">${renderDocxBlocksHtml(entry.docxPreview)}</div>`;
          } else if (entry.previewKind === "image") {
            previewPane.innerHTML = `${crumb}<div class="image-viewer-frame"><img class="img-fit" src="${escapeHtml(entry.contentUrl)}" alt="${escapeHtml(entry.name)}" /></div>`;
          } else if (entry.previewKind === "pdf") {
            previewPane.innerHTML = entry.pdfPreview?.pages?.length
              ? `${crumb}<div class="pdf-pages-viewer">${renderPdfPagesHtml(entry.pdfPreview, [])}</div>`
              : `${crumb}<object class="pdf-viewer" data="${escapeHtml(entry.contentUrl)}" type="application/pdf"><iframe class="pdf-viewer" src="${escapeHtml(entry.contentUrl)}" title="${escapeHtml(entry.name)}"></iframe></object>`;
          } else {
            previewPane.innerHTML = `${crumb}<div class="docx-viewer"><p class="muted-text">Binary file (${escapeHtml(formatBytes(entry.uncompressedBytes))}).</p></div>`;
          }
        } catch (err) {
          previewPane.innerHTML = `<div class="docx-viewer"><p class="muted-text">${escapeHtml(err.message)}</p></div>`;
        }
      };

      const entryBtns = Array.from(tree?.querySelectorAll("[data-inline-zip-path]") || []);
      entryBtns.forEach((btn) => {
        btn.addEventListener("click", () => {
          entryBtns.forEach((b) => b.classList.remove("active"));
          btn.classList.add("active");
          loadEntry(btn.dataset.inlineZipPath);
        });
      });
      if (entryBtns.length > 0) {
        entryBtns[0].classList.add("active");
        loadEntry(entryBtns[0].dataset.inlineZipPath);
      }
    }
  }

  /** Opens an in-browser read-only preview modal for a task cover photo or starter reference file. */
  async function openInspectAttachmentModal(task, attachment) {
    openModal(`Reference — ${attachment.fileName || "Attachment"}`, `<p class="muted-text">Loading preview...</p>`, null, "modal-wide");
    try {
      const data = await apiRequest(attachment.inspectUrl || `/api/tasks/${task.id}/attachments/${attachment.id}/inspect`);
      renderInlineAttachmentViewer(el.modalBody, el.modalTitle, data, closeModal, "ref");
    } catch (err) {
      el.modalBody.innerHTML = `<p class="muted-text">${escapeHtml(err.message)}</p>`;
    }
  }

  /** Opens a layered inline preview modal for files uploaded inside a Comment Thread reply without closing the thread. */
  async function openThreadReplyAttachmentPreview(reply) {
    el.inlinePreviewTitle.textContent = reply.attachmentFileName || "Reply Attachment";
    el.inlinePreviewBody.innerHTML = `<p class="muted-text">Loading inline viewer...</p>`;
    el.inlinePreviewBackdrop.classList.remove("hidden");
    try {
      const data = await apiRequest(reply.attachmentInspectUrl || `/api/threads/replies/${reply.id}/inspect`);
      renderInlineAttachmentViewer(el.inlinePreviewBody, el.inlinePreviewTitle, data, closeInlinePreview, "reply");
    } catch (err) {
      el.inlinePreviewBody.innerHTML = `
        <p class="muted-text">${escapeHtml(err.message)}</p>
        <div class="modal-footer" style="margin-top:12px;">
          <button type="button" class="btn btn-secondary" id="btnErrClosePreview">Close</button>
        </div>
      `;
      el.inlinePreviewBody.querySelector("#btnErrClosePreview")?.addEventListener("click", closeInlinePreview);
    }
  }

  /** Builds selectable Module/Requirement options across the active task and sibling tasks in the Space. */
  async function loadModuleLinkOptions(currentTask) {
    const options = [];
    const seenReqIds = new Set();

    const addTaskModules = (taskObj, prefixLabel) => {
      (taskObj?.requirements || []).forEach((r) => {
        if (seenReqIds.has(r.id)) return;
        seenReqIds.add(r.id);
        options.push({
          taskId: taskObj.id,
          requirementId: r.id,
          title: r.title,
          label: `${prefixLabel} — ${r.title}`
        });
      });
    };

    addTaskModules(currentTask, `#${currentTask.taskNumber} (This task)`);

    const siblingSummaries = (state.allGroupTasks || []).filter((t) => t.id !== currentTask.id).slice(0, 12);
    if (siblingSummaries.length > 0) {
      const siblingDetails = await Promise.all(
        siblingSummaries.map((s) => apiRequest(`/api/tasks/${s.id}`).catch(() => null))
      );
      siblingDetails.filter(Boolean).forEach((sib) => {
        addTaskModules(sib, `#${sib.taskNumber} ${sib.title}`);
      });
    }

    return options;
  }

  /** Computes compact 2-letter initials and a consistent calm avatar tint for a participant name. */
  function resolveDiscordAvatar(name) {
    const clean = String(name || "TM").trim();
    const parts = clean.split(/\s+/).filter(Boolean);
    const initials = parts.length >= 2
      ? `${parts[0][0]}${parts[parts.length - 1][0]}`.toUpperCase()
      : clean.slice(0, 2).toUpperCase();
    const palette = ["#2563eb", "#0d9488", "#7c3aed", "#db2777", "#d97706", "#0284c7"];
    let hash = 0;
    for (let i = 0; i < clean.length; i++) hash = (hash * 31 + clean.charCodeAt(i)) >>> 0;
    return { initials, color: palette[hash % palette.length] };
  }

  /** Opens a focused Discord-style Comment Thread Drawer supporting replies, inline file uploads, and clickable module links. */
  async function openCommentThreadDrawer(opts) {
    const {
      threadRootId,
      threadKind = "annotation",
      task,
      submission = null,
      rootAuthor = "Team Member",
      rootTimestamp = null,
      rootBody = "",
      rootExcerpt = "",
      rootColor = "#f59e0b",
      onReplyCountChange = null
    } = opts;

    el.threadDrawerTitle.textContent = "Comment Thread";
    el.threadDrawerSubtitle.textContent = submission
      ? `Proof: ${submission.title || submission.originalFileName || "Submission"} · Task #${task.taskNumber}`
      : `Task #${task.taskNumber}: ${task.title}`;
    el.threadDrawerBody.innerHTML = `<div class="discord-empty-note">Loading thread...</div>`;
    el.threadDrawerBackdrop.classList.remove("hidden");

    try {
      // Gracefully fall back to empty replies if 404 is returned (e.g., fresh/uncreated thread root).
      const repliesPromise = apiRequest(`/api/threads/${threadRootId}/replies`).catch((err) => {
        if (err && err.status === 404) return [];
        throw err;
      });

      const [repliesData, moduleOptions] = await Promise.all([
        repliesPromise,
        loadModuleLinkOptions(task)
      ]);
      let replies = Array.isArray(repliesData) ? repliesData : [];
      let pendingFile = null;
      let pendingModule = null;

      const rootTime = rootTimestamp ? formatDateTime(rootTimestamp) : "";
      const starterAvatar = resolveDiscordAvatar(rootAuthor);
      const moduleSelectOptions = [`<option value="">Select a module to link...</option>`]
        .concat(moduleOptions.map((m) =>
          `<option value="${escapeHtml(m.taskId)}|${escapeHtml(m.requirementId)}|${escapeHtml(m.title)}">${escapeHtml(m.label)}</option>`
        )).join("");

      el.threadDrawerBody.innerHTML = `
        <div id="threadScrollArea" class="thread-scroll-area">
          <div class="discord-starter-quote">
            <span class="discord-avatar" style="background-color:${starterAvatar.color};">${escapeHtml(starterAvatar.initials)}</span>
            <div class="discord-msg-main">
              <div class="discord-starter-meta">
                <strong>${escapeHtml(rootAuthor)}</strong>
                <span class="discord-starter-tag">${escapeHtml(threadKind === "timeline" ? "Activity" : "Highlight")}</span>
                ${rootTime ? `<span class="discord-msg-time">${escapeHtml(rootTime)}</span>` : ""}
              </div>
              ${rootExcerpt ? `<span class="proof-comment-excerpt" style="--annotation-color:${escapeHtml(rootColor)}">“${escapeHtml(rootExcerpt)}”</span>` : ""}
              ${rootBody ? `<p class="thread-reply-body">${escapeHtml(rootBody)}</p>` : `<p class="meta-text" style="margin:0;">Highlighted excerpt</p>`}
            </div>
          </div>

          <div class="discord-divider"><span id="threadDividerLabel">Replies (${replies.length})</span></div>
          <div id="threadRepliesList" class="discord-msg-stream"></div>
        </div>

        <form id="threadReplyForm" class="discord-composer-dock">
          <div id="threadPendingRow" class="discord-pending-row hidden"></div>
          <div id="threadModulePickerRow" class="discord-module-picker-row hidden">
            <select id="threadModuleSelect" class="select-input">${moduleSelectOptions}</select>
            <button type="button" id="btnHideModulePicker" class="btn btn-secondary btn-xs">Done</button>
          </div>
          <div class="discord-composer-bar">
            <input id="threadFileInput" type="file" class="hidden" accept="${Array.from(SUPPORTED_UPLOAD_EXTENSIONS).join(",")}" />
            <button type="button" id="btnThreadPickFile" class="discord-composer-tool" title="Attach file (image, PDF, DOCX, code, ZIP)">+ File</button>
            <button type="button" id="btnThreadToggleModule" class="discord-composer-tool" title="Link a module / requirement"># Module</button>
            <textarea id="threadMessageInput" rows="1" class="discord-composer-input" placeholder="Reply to thread..."></textarea>
            <button type="submit" id="btnSendThreadReply" class="btn btn-primary btn-xs btn-nowrap">Send</button>
          </div>
        </form>
      `;

      const scrollArea = el.threadDrawerBody.querySelector("#threadScrollArea");
      const repliesList = el.threadDrawerBody.querySelector("#threadRepliesList");
      const dividerLabel = el.threadDrawerBody.querySelector("#threadDividerLabel");
      const fileInput = el.threadDrawerBody.querySelector("#threadFileInput");
      const btnPickFile = el.threadDrawerBody.querySelector("#btnThreadPickFile");
      const btnToggleModule = el.threadDrawerBody.querySelector("#btnThreadToggleModule");
      const modulePickerRow = el.threadDrawerBody.querySelector("#threadModulePickerRow");
      const moduleSelect = el.threadDrawerBody.querySelector("#threadModuleSelect");
      const pendingRow = el.threadDrawerBody.querySelector("#threadPendingRow");
      const msgInput = el.threadDrawerBody.querySelector("#threadMessageInput");

      const renderPendingChips = () => {
        const chips = [];
        if (pendingFile) {
          chips.push(`
            <span class="discord-pending-pill">
              <strong>${escapeHtml(pendingFile.name)}</strong> (${escapeHtml(formatBytes(pendingFile.size))})
              <button type="button" class="discord-pending-clear" id="btnClearPendingFile" title="Remove attachment">&times;</button>
            </span>
          `);
        }
        if (pendingModule) {
          chips.push(`
            <span class="discord-pending-pill">
              Module: <strong>${escapeHtml(pendingModule.title)}</strong>
              <button type="button" class="discord-pending-clear" id="btnClearPendingModule" title="Remove linked module">&times;</button>
            </span>
          `);
        }

        if (chips.length === 0) {
          pendingRow.innerHTML = "";
          pendingRow.classList.add("hidden");
        } else {
          pendingRow.innerHTML = chips.join("");
          pendingRow.classList.remove("hidden");
          pendingRow.querySelector("#btnClearPendingFile")?.addEventListener("click", () => {
            pendingFile = null;
            fileInput.value = "";
            renderPendingChips();
          });
          pendingRow.querySelector("#btnClearPendingModule")?.addEventListener("click", () => {
            pendingModule = null;
            moduleSelect.value = "";
            btnToggleModule.classList.remove("active");
            renderPendingChips();
          });
        }
      };

      const renderReplies = () => {
        dividerLabel.textContent = `Replies (${replies.length})`;
        if (typeof onReplyCountChange === "function") {
          onReplyCountChange(replies.length);
        }

        if (replies.length === 0) {
          repliesList.innerHTML = `<div class="discord-empty-note">No replies yet — start the thread below.</div>`;
          return;
        }

        repliesList.innerHTML = replies.map((r) => {
          const av = resolveDiscordAvatar(r.authorName);
          const extTag = r.languageDisplayName || (r.attachmentFileName?.includes(".") ? r.attachmentFileName.split(".").pop().toUpperCase().slice(0, 5) : "FILE");
          const attachmentHtml = r.attachmentFileName ? `
            <div class="discord-attachment-chip">
              <div class="thread-reply-attachment-meta">
                <span class="proof-type-tile" style="height:26px;min-width:32px;font-size:10px;">${escapeHtml(extTag)}</span>
                <div style="min-width:0;">
                  <div class="thread-reply-attachment-name" title="${escapeHtml(r.attachmentFileName)}">${escapeHtml(r.attachmentFileName)}</div>
                  <div class="meta-text">${escapeHtml(formatBytes(r.attachmentSizeBytes))}</div>
                </div>
              </div>
              <button type="button" class="btn btn-secondary btn-xs btn-nowrap" data-preview-reply="${r.id}">View Inline</button>
            </div>
          ` : "";

          const moduleChipHtml = r.linkedRequirementId ? `
            <button type="button" class="thread-module-chip" data-jump-task="${escapeHtml(r.linkedTaskId || r.taskId)}" data-jump-req="${escapeHtml(r.linkedRequirementId)}">
              # ${escapeHtml(r.linkedModuleTitle || "Open Module")} ↗
            </button>
          ` : "";

          return `
            <div class="discord-msg-row">
              <span class="discord-avatar" style="background-color:${av.color};">${escapeHtml(av.initials)}</span>
              <div class="discord-msg-main">
                <div class="discord-msg-head">
                  <div class="discord-msg-author-row">
                    <span class="discord-msg-author">${escapeHtml(r.authorName)}</span>
                    <span class="discord-msg-time">${escapeHtml(formatDateTime(r.createdAtUtc))}</span>
                  </div>
                  <button type="button" class="btn-ghost btn-xs btn-danger-text discord-msg-remove" data-del-reply="${r.id}">Remove</button>
                </div>
                ${r.messageBody ? `<p class="thread-reply-body">${escapeHtml(r.messageBody)}</p>` : ""}
                ${attachmentHtml}
                ${moduleChipHtml}
              </div>
            </div>
          `;
        }).join("");

        repliesList.querySelectorAll("[data-preview-reply]").forEach((btn) => {
          btn.addEventListener("click", () => {
            const target = replies.find((item) => item.id === btn.dataset.previewReply);
            if (target) openThreadReplyAttachmentPreview(target);
          });
        });

        repliesList.querySelectorAll("[data-jump-req]").forEach((chip) => {
          chip.addEventListener("click", () => {
            jumpToLinkedModule(chip.dataset.jumpTask, chip.dataset.jumpReq);
          });
        });

        repliesList.querySelectorAll("[data-del-reply]").forEach((btn) => {
          btn.addEventListener("click", async () => {
            try {
              await apiRequest(`/api/threads/replies/${btn.dataset.delReply}`, { method: "DELETE" });
              replies = replies.filter((item) => item.id !== btn.dataset.delReply);
              renderReplies();
              await loadTaskDetailSilently(task.id);
            } catch (err) {
              showToast(err.message, "error");
            }
          });
        });
      };

      renderReplies();

      btnPickFile.addEventListener("click", () => fileInput.click());

      fileInput.addEventListener("change", () => {
        const picked = fileInput.files?.[0] || null;
        if (picked) {
          const errMsg = validatePickedFile(picked, null);
          if (errMsg) {
            showToast(errMsg, "error");
            fileInput.value = "";
            pendingFile = null;
            renderPendingChips();
            return;
          }
        }
        pendingFile = picked;
        renderPendingChips();
      });

      btnToggleModule.addEventListener("click", () => {
        const willOpen = modulePickerRow.classList.contains("hidden");
        modulePickerRow.classList.toggle("hidden", !willOpen);
        btnToggleModule.classList.toggle("active", willOpen || Boolean(pendingModule));
        if (willOpen) moduleSelect.focus();
      });

      el.threadDrawerBody.querySelector("#btnHideModulePicker").addEventListener("click", () => {
        modulePickerRow.classList.add("hidden");
        btnToggleModule.classList.toggle("active", Boolean(pendingModule));
      });

      moduleSelect.addEventListener("change", () => {
        const raw = moduleSelect.value;
        if (!raw) {
          pendingModule = null;
        } else {
          const parts = raw.split("|");
          pendingModule = {
            taskId: parts[0] || "",
            requirementId: parts[1] || "",
            title: parts.slice(2).join("|") || "Module"
          };
        }
        btnToggleModule.classList.toggle("active", Boolean(pendingModule));
        renderPendingChips();
      });

      msgInput.addEventListener("keydown", (e) => {
        if (e.key === "Enter" && !e.shiftKey) {
          e.preventDefault();
          el.threadDrawerBody.querySelector("#threadReplyForm").requestSubmit();
        }
      });

      el.threadDrawerBody.querySelector("#threadReplyForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const messageBody = msgInput.value.trim();

        if (!messageBody && !pendingFile && !pendingModule?.requirementId) {
          showToast("Write a reply, attach a file, or link a module first.", "info");
          return;
        }

        const fd = new FormData();
        fd.append("taskId", task.id);
        fd.append("threadKind", threadKind);
        if (submission?.id) fd.append("submissionId", submission.id);
        if (state.selectedActorId) fd.append("authorMemberId", state.selectedActorId);
        if (messageBody) fd.append("messageBody", messageBody);
        if (pendingFile) fd.append("file", pendingFile);
        if (pendingModule?.taskId) fd.append("linkedTaskId", pendingModule.taskId);
        if (pendingModule?.requirementId) fd.append("linkedRequirementId", pendingModule.requirementId);
        if (pendingModule?.title) fd.append("linkedModuleTitle", pendingModule.title);

        try {
          const created = await apiRequest(`/api/threads/${threadRootId}/replies`, { method: "POST", body: fd });
          replies.push(created);
          msgInput.value = "";
          moduleSelect.value = "";
          fileInput.value = "";
          pendingFile = null;
          pendingModule = null;
          modulePickerRow.classList.add("hidden");
          btnToggleModule.classList.remove("active");
          renderPendingChips();
          renderReplies();
          scrollArea.scrollTop = scrollArea.scrollHeight;
          await loadTaskDetailSilently(task.id);
        } catch (err) {
          if (err && err.status === 404) {
            showToast("Thread endpoint not active yet — restart dotnet run to apply backend updates.", "error");
          } else {
            showToast(err.message, "error");
          }
        }
      });
    } catch (err) {
      el.threadDrawerBody.innerHTML = `<div class="discord-empty-note">${escapeHtml(err.message)}</div>`;
    }
  }

  /** Switches between Workspace, Calendar, and Spaces views from the left icon rail. */
  function switchNavView(viewName) {
    state.activeNav = viewName;
    const views = {
      workspace: [el.navWorkspace, el.workspaceView],
      calendar: [el.navCalendar, el.calendarView],
      spaces: [el.navSpaces, el.spacesView]
    };

    Object.entries(views).forEach(([key, [navBtn, container]]) => {
      const isActive = key === viewName;
      navBtn.classList.toggle("active", isActive);
      navBtn.setAttribute("aria-selected", String(isActive));
      container.classList.toggle("hidden", !isActive);
    });

    if (viewName === "calendar") {
      renderCalendarView();
    } else if (viewName === "spaces") {
      renderSpacesDirectory();
    }
  }

  function initializeCalendarSelectors() {
    const monthNames = [
      "January", "February", "March", "April", "May", "June",
      "July", "August", "September", "October", "November", "December"
    ];
    el.calMonthSelect.innerHTML = monthNames.map((name, month) =>
      `<option value="${month}">${name}</option>`).join("");
    const years = [];
    for (let year = 2020; year <= 2035; year++) {
      years.push(`<option value="${year}">${year}</option>`);
    }
    el.calYearSelect.innerHTML = years.join("");
    selectYearOption(el.calYearSelect, state.calendarYear);
    el.calendarDateJump.placeholder = getUserPreferences().dateFormat === "MM/DD/YYYY"
      ? "MM/DD/YYYY or YYYY-MM-DD"
      : "YYYY-MM-DD or MM/DD/YYYY";
    el.calendarDateJump.addEventListener("keydown", (event) => {
      if (event.key === "Enter") {
        event.preventDefault();
        jumpToCalendarDate();
      }
    });
    el.btnCalendarDateJump.addEventListener("click", jumpToCalendarDate);
    el.calendarDateJump.addEventListener("blur", () => {
      if (!el.calendarDateJump.value.trim()) return;
      const normalized = normalizeDateInput(el.calendarDateJump.value);
      if (normalized) {
        el.calendarDateJump.value = formatDateInputForUser(normalized);
      }
    });
    el.calMonthSelect.addEventListener("change", () => {
      state.calendarMonth = Number(el.calMonthSelect.value);
      renderCalendarView();
    });
    el.calYearSelect.addEventListener("change", () => {
      state.calendarYear = Number(el.calYearSelect.value);
      renderCalendarView();
    });
  }

  function jumpToCalendarDate() {
    const normalized = normalizeDateInput(el.calendarDateJump.value);
    if (!normalized) {
      showToast("Enter a valid date as YYYY-MM-DD or MM/DD/YYYY.", "error");
      el.calendarDateJump.focus();
      return;
    }
    const [year, month] = normalized.split("-").map(Number);
    state.calendarYear = year;
    state.calendarMonth = month - 1;
    selectYearOption(el.calYearSelect, year);
    el.calendarDateJump.value = formatDateInputForUser(normalized);
    renderCalendarView();
  }

  /** Renders the ClickUp-style monthly Calendar view placing dated tasks on calendar cells + unscheduled tray. */
  function renderCalendarView() {
    const year = state.calendarYear;
    const month = state.calendarMonth;
    el.calMonthSelect.value = String(month);
    selectYearOption(el.calYearSelect, year);
    const preferences = getUserPreferences();
    const weekStartsOn = preferences.weekStartsOn === "monday" ? 1 : 0;
    const weekDays = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    el.calendarWeekdays.innerHTML = Array.from({ length: 7 }, (_, index) =>
      `<span>${weekDays[(weekStartsOn + index) % 7]}</span>`).join("");

    const tasksSource = state.calendarStatusFilter
      ? state.allGroupTasks.filter((t) => t.status === state.calendarStatusFilter)
      : state.allGroupTasks;

    const tasksByDate = new Map();
    const unscheduled = [];
    tasksSource.forEach((t) => {
      if (!t.dueDateUtc) {
        unscheduled.push(t);
        return;
      }

      const dateKey = String(t.dueDateUtc).slice(0, 10);
      if (!tasksByDate.has(dateKey)) tasksByDate.set(dateKey, []);
      tasksByDate.get(dateKey).push(t);
    });

    const firstOfMonth = new Date(Date.UTC(year, month, 1));
    const startOffset = (firstOfMonth.getUTCDay() - weekStartsOn + 7) % 7;
    const daysInMonth = new Date(Date.UTC(year, month + 1, 0)).getUTCDate();
    const totalCells = 42;

    const today = new Date();
    const todayIso = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, "0")}-${String(today.getDate()).padStart(2, "0")}`;

    let cellsHtml = "";
    for (let i = 0; i < totalCells; i++) {
      const cellDate = new Date(Date.UTC(year, month, 1 - startOffset + i));
      const cYear = cellDate.getUTCFullYear();
      const cMonth = cellDate.getUTCMonth();
      const cDay = cellDate.getUTCDate();
      const dateIso = `${cYear}-${String(cMonth + 1).padStart(2, "0")}-${String(cDay).padStart(2, "0")}`;
      const isOutside = cMonth !== month;
      const isToday = dateIso === todayIso;
      const dayTasks = tasksByDate.get(dateIso) || [];

      const pillsHtml = dayTasks.map((t) => `
        <button type="button" class="calendar-task-pill" data-cal-task="${t.id}" title="#${t.taskNumber} ${escapeHtml(t.title)} (${escapeHtml(formatLabel(t.status))})">
          ${t.coverUrl
            ? `<img class="cal-pill-thumb" src="${escapeHtml(t.coverUrl)}" alt="" />`
            : `<span class="cal-pill-dot status-${escapeHtml(t.status)}" aria-hidden="true"></span>`}
          <span class="cal-pill-title">#${t.taskNumber} ${escapeHtml(t.title)}</span>
        </button>
      `).join("");

      cellsHtml += `
        <div class="calendar-day ${isOutside ? "is-outside" : ""} ${isToday ? "is-today" : ""}">
          <div class="calendar-day-head">
            <span class="calendar-day-num">${cDay}</span>
            <button type="button" class="calendar-day-add" data-cal-add-date="${dateIso}" title="Create task due ${dateIso}" aria-label="Create task due ${dateIso}">+</button>
          </div>
          <div class="calendar-day-tasks">${pillsHtml}</div>
        </div>
      `;
    }

    el.calendarGrid.innerHTML = cellsHtml;
    el.calendarGrid.querySelectorAll("[data-cal-task]").forEach((btn) => {
      btn.addEventListener("click", async () => {
        await loadTaskDetail(btn.dataset.calTask);
        switchNavView("workspace");
      });
    });

    el.calendarGrid.querySelectorAll("[data-cal-add-date]").forEach((btn) => {
      btn.addEventListener("click", () => {
        const group = getActiveGroup();
        if (group) openTaskModal(group, null, btn.dataset.calAddDate);
      });
    });

    el.unscheduledCountBadge.textContent = String(unscheduled.length);
    if (unscheduled.length === 0) {
      el.unscheduledTaskList.innerHTML = `<li class="muted-text">All tasks in this filter have due dates.</li>`;
    } else {
      el.unscheduledTaskList.innerHTML = unscheduled.map((t) => `
        <li class="unscheduled-item" data-cal-task="${t.id}">
          ${t.coverUrl
            ? `<img class="cal-pill-thumb" src="${escapeHtml(t.coverUrl)}" alt="" />`
            : `<span class="cal-pill-dot status-${escapeHtml(t.status)}" aria-hidden="true"></span>`}
          <div style="min-width:0;flex:1;">
            <div style="font-size:12.5px;font-weight:600;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;">#${t.taskNumber} ${escapeHtml(t.title)}</div>
            <div class="meta-text" style="font-size:11px;">${escapeHtml(formatLabel(t.status))} · ${escapeHtml(t.priority)}</div>
          </div>
        </li>
      `).join("");

      el.unscheduledTaskList.querySelectorAll("[data-cal-task]").forEach((row) => {
        row.addEventListener("click", async () => {
          await loadTaskDetail(row.dataset.calTask);
          switchNavView("workspace");
        });
      });
    }
  }

  /** Renders the MS Teams-inspired Spaces tile directory view. */
  function renderSpacesDirectory() {
    if (state.groups.length === 0) {
      el.spacesDirectoryGrid.innerHTML = `<div class="surface-card"><p class="muted-text">No project spaces yet. Click <strong>+ New Space</strong> to create one.</p></div>`;
      return;
    }

    el.spacesDirectoryGrid.innerHTML = state.groups.map((g) => {
      const taskCount = g.id === state.selectedGroupId ? state.allGroupTasks.length : (g.taskCount ?? 0);
      const memberCount = (g.members || []).length;
      const isActive = g.id === state.selectedGroupId;
      const coverUrl = resolveSpaceThumbnailUrl(g);
      const coverStyle = coverUrl
        ? `background-image:linear-gradient(180deg,rgba(15,23,42,.06),rgba(15,23,42,.78)),url('${escapeHtml(coverUrl)}')`
        : `background-color:${resolveSpaceTileColor(g)};background-image:linear-gradient(145deg,${resolveSpaceTileColor(g)},rgba(15,23,42,.68))`;
      return `
        <article class="surface-card space-directory-card">
          <div class="space-card-cover" style="${coverStyle}" role="img" aria-label="Cover photo for ${escapeHtml(g.name)}">
            <div class="space-cover-heading">
              <span class="space-cover-code">${escapeHtml(g.courseCode)}</span>
              ${isActive ? `<span class="space-cover-active">Active</span>` : ""}
            </div>
            <h3>${escapeHtml(g.name)}</h3>
          </div>
          <div class="space-directory-content">
            <p class="meta-text">${taskCount} ${taskCount === 1 ? "task" : "tasks"} · ${memberCount} ${memberCount === 1 ? "member" : "members"}</p>
            ${g.description ? `<p class="group-desc">${escapeHtml(g.description)}</p>` : ""}
          </div>
          <div class="space-directory-actions">
            <button type="button" class="btn btn-secondary btn-xs" data-dir-edit="${g.id}">Edit Cover</button>
            <button type="button" class="btn btn-primary btn-xs" data-dir-open="${g.id}">Open Space</button>
          </div>
        </article>
      `;
    }).join("");

    el.spacesDirectoryGrid.querySelectorAll("[data-dir-open]").forEach((btn) => {
      btn.addEventListener("click", async () => {
        const nextId = btn.dataset.dirOpen;
        if (nextId !== state.selectedGroupId) {
          state.selectedGroupId = nextId;
          state.selectedTask = null;
          renderGroupSelector();
          renderActiveGroup();
          await loadTasksForSelectedGroup();
        }
        switchNavView("workspace");
      });
    });

    el.spacesDirectoryGrid.querySelectorAll("[data-dir-edit]").forEach((btn) => {
      btn.addEventListener("click", () => {
        const target = state.groups.find((g) => g.id === btn.dataset.dirEdit);
        if (target) openGroupModal(target);
      });
    });
  }

  function openTaskModal(group, existingTask = null, defaultDueDate = null) {
    const isEdit = Boolean(existingTask);
    const memberOptions = [`<option value="">Unassigned</option>`]
      .concat((group.members || []).map((m) =>
        `<option value="${m.id}" ${existingTask?.assignedMemberId === m.id ? "selected" : ""}>${escapeHtml(m.fullName)} (${escapeHtml(m.role)})</option>`
      )).join("");

    const dueValue = existingTask?.dueDateUtc
      ? formatDateInputForUser(existingTask.dueDateUtc.slice(0, 10))
      : (defaultDueDate ? formatDateInputForUser(defaultDueDate) : "");
    let pendingCoverFile = null;
    let removeExistingCover = false;
    let coverPreviewObjectUrl = null;
    let queuedRefFiles = [];
    let existingRefs = [...(existingTask?.referenceFiles || [])];
    const deletedExistingRefIds = new Set();

    openModal(isEdit ? `Edit task #${existingTask.taskNumber}` : "Create task", `
      <form id="taskForm" class="form-stack">
        <label class="field-label">Title *
          <input name="title" class="text-input" required value="${escapeHtml(existingTask?.title || "")}" placeholder="e.g., Implement SQLite persistence layer" />
        </label>
        <label class="field-label">Module Description
          <textarea name="description" class="textarea-input" placeholder="Summarize module scope and deliverables...">${escapeHtml(existingTask?.description || "")}</textarea>
        </label>
        <div style="display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:10px;">
          <label class="field-label">Priority
            <select name="priority" class="select-input">
              ${["Low", "Medium", "High", "Critical"].map((p) =>
                `<option value="${p}" ${(existingTask?.priority || "Medium") === p ? "selected" : ""}>${p}</option>`
              ).join("")}
            </select>
          </label>
          <label class="field-label">Assignee
            <select name="assignedMemberId" class="select-input">${memberOptions}</select>
          </label>
          <div class="field-label task-date-field">
            <label for="taskDueDateInput">Due date (optional)</label>
            <span class="date-input-row">
              <input id="taskDueDateInput" name="dueDateUtc" type="text" inputmode="numeric" class="text-input" value="${dueValue}" placeholder="${getUserPreferences().dateFormat === "MM/DD/YYYY" ? "MM/DD/YYYY or YYYY-MM-DD" : "YYYY-MM-DD or MM/DD/YYYY"}" autocomplete="off" />
              <button id="btnOpenTaskDatePicker" class="btn btn-secondary btn-xs" type="button" aria-expanded="false" aria-controls="taskDatePickerPopover">Calendar</button>
            </span>
            <div id="taskDatePickerPopover" class="task-date-picker-popover hidden">
              <div class="task-date-picker-selects">
                <label class="visually-hidden" for="taskDateMonth">Month</label><select id="taskDateMonth" class="select-input" aria-label="Deadline month"></select>
                <label class="visually-hidden" for="taskDateYear">Year</label><select id="taskDateYear" class="select-input" aria-label="Deadline year"></select>
              </div>
              <div class="task-date-picker-weekdays" aria-hidden="true"><span>Su</span><span>Mo</span><span>Tu</span><span>We</span><span>Th</span><span>Fr</span><span>Sa</span></div>
              <div id="taskDatePickerDays" class="task-date-picker-days"></div>
            </div>
          </div>
        </div>

        <div class="modal-attachment-box">
          <label class="field-label">Cover photo (optional — .png, .jpg, .jpeg, .webp)
            <input id="taskCoverInput" type="file" class="text-input" accept=".png,.jpg,.jpeg,.webp,.gif" />
          </label>
          <div id="taskCoverThumbRow" class="cover-thumb-preview hidden">
            <div style="display:flex;align-items:center;gap:10px;min-width:0;">
              <img id="taskCoverThumbImg" src="" alt="Cover preview" />
              <span id="taskCoverMeta" class="meta-text" style="word-break:break-all;"></span>
            </div>
            <button id="btnRemoveCoverInput" type="button" class="btn btn-secondary btn-xs">Remove cover</button>
          </div>
        </div>

        <div class="modal-attachment-box">
          <label class="field-label">Reference files (optional — rubrics, starter code, specs, PDFs, notes)
            <input id="taskRefFilesInput" type="file" class="text-input" multiple accept="${Array.from(SUPPORTED_UPLOAD_EXTENSIONS).join(",")}" />
          </label>
          <div id="taskRefQueueList" class="ref-file-queue hidden"></div>
        </div>

        <div class="modal-footer">
          <button type="button" class="btn btn-secondary" data-cancel-modal>Cancel</button>
          <button type="submit" class="btn btn-primary">${isEdit ? "Save task" : "Create task"}</button>
        </div>
      </form>
    `, (root) => {
      const coverInput = root.querySelector("#taskCoverInput");
      const coverThumbRow = root.querySelector("#taskCoverThumbRow");
      const coverThumbImg = root.querySelector("#taskCoverThumbImg");
      const coverMeta = root.querySelector("#taskCoverMeta");
      const btnRemoveCover = root.querySelector("#btnRemoveCoverInput");
      const refInput = root.querySelector("#taskRefFilesInput");
      const refQueueList = root.querySelector("#taskRefQueueList");

      const renderCoverPreview = () => {
        if (coverPreviewObjectUrl) {
          URL.revokeObjectURL(coverPreviewObjectUrl);
          coverPreviewObjectUrl = null;
        }

        if (pendingCoverFile) {
          coverPreviewObjectUrl = URL.createObjectURL(pendingCoverFile);
          coverThumbImg.src = coverPreviewObjectUrl;
          coverMeta.textContent = `${pendingCoverFile.name} (${formatBytes(pendingCoverFile.size)})`;
          coverThumbRow.classList.remove("hidden");
        } else if (!removeExistingCover && existingTask?.coverPhoto?.contentUrl) {
          coverThumbImg.src = existingTask.coverPhoto.contentUrl;
          coverMeta.textContent = `${existingTask.coverPhoto.fileName} (${formatBytes(existingTask.coverPhoto.fileSizeBytes)})`;
          coverThumbRow.classList.remove("hidden");
        } else {
          coverThumbImg.src = "";
          coverMeta.textContent = "";
          coverThumbRow.classList.add("hidden");
        }
      };

      const renderRefQueue = () => {
        const visibleExisting = existingRefs.filter((r) => !deletedExistingRefIds.has(r.id));
        if (visibleExisting.length === 0 && queuedRefFiles.length === 0) {
          refQueueList.innerHTML = "";
          refQueueList.classList.add("hidden");
          return;
        }

        refQueueList.classList.remove("hidden");
        refQueueList.innerHTML = [
          ...visibleExisting.map((r) => `
            <div class="ref-queue-item">
              <span>${escapeHtml(r.fileName)} <span class="meta-text">(${escapeHtml(formatBytes(r.fileSizeBytes))})</span></span>
              <button type="button" class="btn-ghost btn-xs btn-danger-text" data-remove-existing-ref="${r.id}">Remove</button>
            </div>
          `),
          ...queuedRefFiles.map((f, idx) => `
            <div class="ref-queue-item">
              <span>${escapeHtml(f.name)} <span class="meta-text">(${escapeHtml(formatBytes(f.size))})</span></span>
              <button type="button" class="btn-ghost btn-xs btn-danger-text" data-remove-queued-ref="${idx}">Remove</button>
            </div>
          `)
        ].join("");

        refQueueList.querySelectorAll("[data-remove-existing-ref]").forEach((btn) => {
          btn.addEventListener("click", () => {
            deletedExistingRefIds.add(btn.dataset.removeExistingRef);
            renderRefQueue();
          });
        });

        refQueueList.querySelectorAll("[data-remove-queued-ref]").forEach((btn) => {
          btn.addEventListener("click", () => {
            const index = Number(btn.dataset.removeQueuedRef);
            queuedRefFiles.splice(index, 1);
            renderRefQueue();
          });
        });
      };

      renderCoverPreview();
      renderRefQueue();
      const dueDateInput = root.querySelector('[name="dueDateUtc"]');
      const datePicker = root.querySelector("#taskDatePickerPopover");
      const monthSelect = root.querySelector("#taskDateMonth");
      const yearSelect = root.querySelector("#taskDateYear");
      const daysGrid = root.querySelector("#taskDatePickerDays");
      const openDatePicker = root.querySelector("#btnOpenTaskDatePicker");
      const monthLabels = [
        "January", "February", "March", "April", "May", "June",
        "July", "August", "September", "October", "November", "December"
      ];
      monthSelect.innerHTML = monthLabels.map((label, month) => `<option value="${month}">${label}</option>`).join("");
      const yearOptions = [];
      for (let year = 2020; year <= 2035; year++) yearOptions.push(`<option value="${year}">${year}</option>`);
      yearSelect.innerHTML = yearOptions.join("");
      const initialDueDate = normalizeDateInput(dueDateInput.value);
      const pickerDate = initialDueDate ? new Date(`${initialDueDate}T00:00:00Z`) : new Date();
      monthSelect.value = String(pickerDate.getUTCMonth());
      selectYearOption(yearSelect, pickerDate.getUTCFullYear());
      const renderTaskDatePicker = () => {
        const year = Number(yearSelect.value);
        const month = Number(monthSelect.value);
        const offset = new Date(Date.UTC(year, month, 1)).getUTCDay();
        const days = new Date(Date.UTC(year, month + 1, 0)).getUTCDate();
        const selectedDate = normalizeDateInput(dueDateInput.value);
        daysGrid.innerHTML = `${Array.from({ length: offset }, () => `<span class="task-date-picker-empty" aria-hidden="true"></span>`).join("")}${Array.from({ length: days }, (_, index) => {
          const day = index + 1;
          const date = `${year}-${String(month + 1).padStart(2, "0")}-${String(day).padStart(2, "0")}`;
          return `<button type="button" class="task-date-picker-day ${selectedDate === date ? "is-selected" : ""}" data-task-date="${date}">${day}</button>`;
        }).join("")}`;
        daysGrid.querySelectorAll("[data-task-date]").forEach((button) => {
          button.addEventListener("click", () => {
            dueDateInput.value = formatDateInputForUser(button.dataset.taskDate);
            datePicker.classList.add("hidden");
            openDatePicker.setAttribute("aria-expanded", "false");
          });
        });
      };
      renderTaskDatePicker();
      dueDateInput.addEventListener("blur", () => {
        const normalized = normalizeDateInput(dueDateInput.value);
        if (normalized) {
          dueDateInput.value = formatDateInputForUser(normalized);
          const parsed = new Date(`${normalized}T00:00:00Z`);
          monthSelect.value = String(parsed.getUTCMonth());
          selectYearOption(yearSelect, parsed.getUTCFullYear());
          renderTaskDatePicker();
        }
      });
      monthSelect.addEventListener("change", renderTaskDatePicker);
      yearSelect.addEventListener("change", renderTaskDatePicker);
      openDatePicker.addEventListener("click", () => {
        const opening = datePicker.classList.contains("hidden");
        datePicker.classList.toggle("hidden", !opening);
        openDatePicker.setAttribute("aria-expanded", String(opening));
      });

      coverInput.addEventListener("change", () => {
        const file = coverInput.files?.[0];
        if (!file) return;
        const ext = file.name.includes(".") ? file.name.slice(file.name.lastIndexOf(".")).toLowerCase() : "";
        if (![".png", ".jpg", ".jpeg", ".webp", ".gif"].includes(ext)) {
          showToast("Cover photo must be a .png, .jpg, .jpeg, .webp, or .gif image.", "error");
          coverInput.value = "";
          return;
        }
        pendingCoverFile = file;
        removeExistingCover = false;
        renderCoverPreview();
      });

      btnRemoveCover.addEventListener("click", () => {
        pendingCoverFile = null;
        coverInput.value = "";
        if (existingTask?.coverPhoto) {
          removeExistingCover = true;
        }
        renderCoverPreview();
      });

      refInput.addEventListener("change", () => {
        const chosen = Array.from(refInput.files || []);
        for (const f of chosen) {
          const invalid = validateSelectedUploadFile(f, null);
          if (invalid) {
            showToast(`${f.name}: ${invalid}`, "error");
            continue;
          }
          if (!queuedRefFiles.some((existing) => existing.name === f.name && existing.size === f.size)) {
            queuedRefFiles.push(f);
          }
        }
        refInput.value = "";
        renderRefQueue();
      });

      root.querySelector("[data-cancel-modal]").addEventListener("click", closeModal);
      root.querySelector("#taskForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const fd = new FormData(e.target);
        const dueDateValue = normalizeDateInput(fd.get("dueDateUtc"));
        if (dueDateValue === null) {
          showToast("Enter a valid date as YYYY-MM-DD or MM/DD/YYYY.", "error");
          return;
        }
        const payload = {
          title: fd.get("title"),
          description: fd.get("description"),
          priority: fd.get("priority"),
          assignedMemberId: fd.get("assignedMemberId") || null,
          dueDateUtc: dueDateValue ? new Date(dueDateValue + "T23:59:59Z").toISOString() : null,
          actorMemberId: state.selectedActorId || null
        };

        try {
          const savedTask = isEdit
            ? await apiRequest(`/api/tasks/${existingTask.id}`, { method: "PUT", body: JSON.stringify(payload) })
            : await apiRequest(`/api/groups/${group.id}/tasks`, { method: "POST", body: JSON.stringify(payload) });

          const targetTaskId = savedTask.id;
          const actorParam = state.selectedActorId ? `?actorMemberId=${state.selectedActorId}` : "";

          if (removeExistingCover && existingTask?.coverPhoto?.id) {
            await apiRequest(`/api/tasks/${targetTaskId}/attachments/${existingTask.coverPhoto.id}${actorParam}`, { method: "DELETE" });
          }

          for (const refId of deletedExistingRefIds) {
            await apiRequest(`/api/tasks/${targetTaskId}/attachments/${refId}${actorParam}`, { method: "DELETE" });
          }

          if (pendingCoverFile) {
            const coverFd = new FormData();
            coverFd.append("kind", "cover");
            if (state.selectedActorId) coverFd.append("actorMemberId", state.selectedActorId);
            coverFd.append("file", pendingCoverFile);
            await apiRequest(`/api/tasks/${targetTaskId}/attachments`, { method: "POST", body: coverFd });
          }

          if (queuedRefFiles.length > 0) {
            const refFd = new FormData();
            refFd.append("kind", "reference");
            if (state.selectedActorId) refFd.append("actorMemberId", state.selectedActorId);
            queuedRefFiles.forEach((f) => refFd.append("files", f));
            await apiRequest(`/api/tasks/${targetTaskId}/attachments`, { method: "POST", body: refFd });
          }

          showToast(isEdit ? "Task updated." : "Task created.", "success");
          closeModal();
          await loadTasksForSelectedGroup(targetTaskId);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    });
  }

  const FILE_EXTENSION_GROUPS = [
    { key: "docs", label: "Documents & Notes", exts: [".pdf", ".docx", ".rtf", ".xlsx", ".pptx", ".html", ".htm", ".txt", ".md"] },
    { key: "code", label: "Code & Config", exts: [".cs", ".js", ".ts", ".jsx", ".tsx", ".html", ".css", ".py", ".java", ".cpp", ".c", ".h", ".sql", ".json", ".xml", ".yaml", ".yml", ".sh", ".ps1"] },
    { key: "archives", label: "Archives", exts: [".zip"] },
    { key: "images", label: "Images", exts: [".png", ".jpg", ".jpeg", ".webp", ".gif"] }
  ];

  function openAddRequirementModal(task) {
    openModal(`Add checklist requirement to #${task.taskNumber}`, `
      <form id="reqForm" class="form-stack">
        <label class="field-label">Requirement type *
          <select id="reqKindSelect" name="kind" class="select-input">
            <option value="File">File / Code / Multi-source Deliverable</option>
            <option value="Link">External Link</option>
            <option value="TextNote">Written Note</option>
            <option value="Approval">Reviewer Sign-off</option>
          </select>
        </label>
        <label class="field-label">Title *
          <input name="title" class="text-input" required placeholder="e.g., Attach final report PDF" />
        </label>
        <label class="field-label">Module Description (optional)
          <textarea name="description" class="textarea-input" placeholder="Describe module scope and what counts as acceptable proof..."></textarea>
        </label>
        <div id="reqDynamicFields" class="form-stack"></div>
        <label class="checkbox-row">
          <input type="checkbox" name="isMandatory" checked />
          Required before task completion
        </label>
        <div class="modal-footer">
          <button type="button" class="btn btn-secondary" data-cancel-modal>Cancel</button>
          <button type="submit" class="btn btn-primary">Add requirement</button>
        </div>
      </form>
    `, (root) => {
      const kindSelect = root.querySelector("#reqKindSelect");
      const dynamicBox = root.querySelector("#reqDynamicFields");

      function renderDynamicFields() {
        const kind = kindSelect.value;
        if (kind === "File") {
          const allExts = FILE_EXTENSION_GROUPS.flatMap((g) => g.exts);
          const groupsHtml = FILE_EXTENSION_GROUPS.map((group) => `
            <div>
              <span class="ext-group-label">${escapeHtml(group.label)}</span>
              <div class="ext-chip-grid">
                ${group.exts.map((ext) => `
                  <label class="ext-chip selected" data-ext-chip="${escapeHtml(ext)}">
                    <input type="checkbox" value="${escapeHtml(ext)}" checked />
                    <span>${escapeHtml(ext)}</span>
                  </label>
                `).join("")}
              </div>
            </div>
          `).join("");

          dynamicBox.innerHTML = `
            <div class="field-label">Allowed file extensions (select multiple)
              <input type="hidden" name="allowedExtensionsCsv" id="allowedExtensionsCsvInput" value="${escapeHtml(allExts.join(","))}" />
              <div class="ext-picker-box">
                <div class="ext-preset-row">
                  <button type="button" class="btn btn-secondary btn-xs" data-ext-preset="all">All</button>
                  <button type="button" class="btn btn-secondary btn-xs" data-ext-preset="docs">Docs Only</button>
                  <button type="button" class="btn btn-secondary btn-xs" data-ext-preset="code">Code Only</button>
                  <button type="button" class="btn btn-secondary btn-xs" data-ext-preset="docs_zip">Docs + ZIP</button>
                  <button type="button" class="btn btn-secondary btn-xs" data-ext-preset="images">Images</button>
                  <button type="button" class="btn btn-secondary btn-xs" data-ext-preset="clear">Clear (Any)</button>
                </div>
                <div class="ext-groups">${groupsHtml}</div>
                <div id="extSummaryLine" class="ext-summary-line">Selected (${allExts.length}): All supported formats</div>
              </div>
            </div>
            <label class="field-label">Max file size (MB)
              <input name="maxFileSizeMb" type="number" min="1" max="25" class="text-input" value="10" />
            </label>
            <label class="checkbox-row">
              <input type="checkbox" name="requireReviewerVerification" />
              Require reviewer verification after submission
            </label>
          `;

          const hiddenInput = dynamicBox.querySelector("#allowedExtensionsCsvInput");
          const summaryLine = dynamicBox.querySelector("#extSummaryLine");
          const chips = Array.from(dynamicBox.querySelectorAll("[data-ext-chip]"));

          const syncExtensions = () => {
            const selected = [];
            chips.forEach((chip) => {
              const cb = chip.querySelector("input[type='checkbox']");
              const isChecked = Boolean(cb && cb.checked);
              chip.classList.toggle("selected", isChecked);
              if (isChecked) selected.push(cb.value);
            });
            hiddenInput.value = selected.join(",");
            if (selected.length === 0) {
              summaryLine.textContent = "Any supported file extension (no restriction)";
            } else if (selected.length === allExts.length) {
              summaryLine.textContent = `Selected (${selected.length}): All supported formats`;
            } else {
              const preview = selected.slice(0, 8).join(", ");
              summaryLine.textContent = selected.length > 8
                ? `Selected (${selected.length}): ${preview}, +${selected.length - 8} more`
                : `Selected (${selected.length}): ${preview}`;
            }
          };

          chips.forEach((chip) => {
            chip.querySelector("input")?.addEventListener("change", syncExtensions);
          });

          const applyPreset = (presetKey) => {
            let targetSet = new Set();
            if (presetKey === "all") {
              targetSet = new Set(allExts);
            } else if (presetKey === "docs") {
              targetSet = new Set(FILE_EXTENSION_GROUPS.find((g) => g.key === "docs").exts);
            } else if (presetKey === "code") {
              targetSet = new Set(FILE_EXTENSION_GROUPS.find((g) => g.key === "code").exts);
            } else if (presetKey === "docs_zip") {
              targetSet = new Set([
                ...FILE_EXTENSION_GROUPS.find((g) => g.key === "docs").exts,
                ...FILE_EXTENSION_GROUPS.find((g) => g.key === "archives").exts
              ]);
            } else if (presetKey === "images") {
              targetSet = new Set(FILE_EXTENSION_GROUPS.find((g) => g.key === "images").exts);
            }
            chips.forEach((chip) => {
              const cb = chip.querySelector("input[type='checkbox']");
              if (cb) cb.checked = targetSet.has(cb.value);
            });
            syncExtensions();
          };

          dynamicBox.querySelectorAll("[data-ext-preset]").forEach((btn) => {
            btn.addEventListener("click", () => applyPreset(btn.dataset.extPreset));
          });
        } else if (kind === "Link") {
          dynamicBox.innerHTML = `
            <label class="field-label">Required host or prefix (optional)
              <input name="requiredHostPrefix" class="text-input" placeholder="e.g., github.com" />
            </label>
            <label class="checkbox-row">
              <input type="checkbox" name="requireReviewerVerification" />
              Require reviewer verification after submission
            </label>
          `;
        } else if (kind === "TextNote") {
          dynamicBox.innerHTML = `
            <label class="field-label">Minimum character count
              <input name="minimumCharacterCount" type="number" min="1" max="5000" class="text-input" value="25" />
            </label>
            <label class="checkbox-row">
              <input type="checkbox" name="requireReviewerVerification" />
              Require reviewer verification after submission
            </label>
          `;
        } else {
          dynamicBox.innerHTML = `
            <label class="field-label">Required approvals
              <input name="requiredApprovals" type="number" min="1" max="5" class="text-input" value="1" />
            </label>
            <label class="field-label">Required reviewer role
              <select name="requiredReviewerRole" class="select-input">
                <option value="">Any group member</option>
                <option value="Reviewer" selected>Reviewer or Lead</option>
                <option value="Lead">Lead only</option>
              </select>
            </label>
          `;
        }
      }

      renderDynamicFields();
      kindSelect.addEventListener("change", renderDynamicFields);
      root.querySelector("[data-cancel-modal]").addEventListener("click", closeModal);

      root.querySelector("#reqForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const fd = new FormData(e.target);
        const maxMb = Number(fd.get("maxFileSizeMb") || 10);
        const payload = {
          kind: fd.get("kind"),
          title: fd.get("title"),
          description: fd.get("description"),
          isMandatory: fd.get("isMandatory") === "on",
          allowedExtensionsCsv: fd.get("allowedExtensionsCsv") || null,
          maxFileSizeBytes: maxMb * 1024 * 1024,
          requiredHostPrefix: fd.get("requiredHostPrefix") || null,
          minimumCharacterCount: fd.get("minimumCharacterCount") ? Number(fd.get("minimumCharacterCount")) : null,
          requiredApprovals: fd.get("requiredApprovals") ? Number(fd.get("requiredApprovals")) : null,
          requiredReviewerRole: fd.get("requiredReviewerRole") || null,
          requireReviewerVerification: fd.get("requireReviewerVerification") === "on",
          actorMemberId: state.selectedActorId || null
        };

        try {
          await apiRequest(`/api/tasks/${task.id}/requirements`, { method: "POST", body: JSON.stringify(payload) });
          showToast("Requirement added.", "success");
          closeModal();
          await loadTasksForSelectedGroup(task.id);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    });
  }

  function openRejectSubmissionModal(taskId, submissionId) {
    openModal("Request changes on proof", `
      <form id="rejectForm" class="form-stack">
        <label class="field-label">Reason (required) *
          <textarea name="notes" class="textarea-input" required placeholder="Explain what needs to be updated before re-submission..."></textarea>
        </label>
        <div class="modal-footer">
          <button type="button" class="btn btn-secondary" data-cancel-modal>Cancel</button>
          <button type="submit" class="btn btn-secondary btn-danger-text">Request changes</button>
        </div>
      </form>
    `, (root) => {
      root.querySelector("[data-cancel-modal]").addEventListener("click", closeModal);
      root.querySelector("#rejectForm").addEventListener("submit", async (e) => {
        e.preventDefault();
        const notes = new FormData(e.target).get("notes");
        try {
          await apiRequest(`/api/tasks/${taskId}/submissions/${submissionId}/reject`, {
            method: "POST",
            body: JSON.stringify({ reviewerMemberId: state.selectedActorId, notes })
          });
          showToast("Changes requested.", "info");
          closeModal();
          await loadTasksForSelectedGroup(taskId);
        } catch (err) {
          showToast(err.message, "error");
        }
      });
    });
  }

  async function transitionSelectedTask(targetStatus) {
    const task = state.selectedTask;
    if (!task) return;
    try {
      await apiRequest(`/api/tasks/${task.id}/status`, {
        method: "POST",
        body: JSON.stringify({ targetStatus, actorMemberId: state.selectedActorId || null })
      });
      el.blockerAlert.classList.add("hidden");
      showToast(`Moved to ${formatLabel(targetStatus)}.`, "success");
      await loadTasksForSelectedGroup(task.id);
    } catch (err) {
      if (err.status === 409 && err.payload?.blockers) {
        el.blockerAlertSummary.textContent = err.message;
        el.blockerAlertList.innerHTML = err.payload.blockers
          .map((b) => `<li><strong>${escapeHtml(b.title)}:</strong> ${escapeHtml(b.blockerReason)}</li>`)
          .join("");
        el.blockerAlert.classList.remove("hidden");
        showToast("Completion locked until mandatory requirements pass.", "error");
        await loadTaskDetail(task.id);
        el.blockerAlert.classList.remove("hidden");
      } else {
        showToast(err.message, "error");
      }
    }
  }

  // --- Event Bindings ---

  [el.navWorkspace, el.navCalendar, el.navSpaces].forEach((navBtn) => {
    navBtn.addEventListener("click", () => switchNavView(navBtn.dataset.nav));
  });

  el.btnCalPrev.addEventListener("click", () => {
    state.calendarMonth -= 1;
    if (state.calendarMonth < 0) {
      state.calendarMonth = 11;
      state.calendarYear -= 1;
    }
    renderCalendarView();
  });

  el.btnCalNext.addEventListener("click", () => {
    state.calendarMonth += 1;
    if (state.calendarMonth > 11) {
      state.calendarMonth = 0;
      state.calendarYear += 1;
    }
    renderCalendarView();
  });

  el.btnCalToday.addEventListener("click", () => {
    const today = new Date();
    state.calendarYear = today.getFullYear();
    state.calendarMonth = today.getMonth();
    renderCalendarView();
  });

  el.calStatusFilterBar.querySelectorAll("[data-cal-status]").forEach((tab) => {
    tab.addEventListener("click", () => {
      el.calStatusFilterBar.querySelectorAll("[data-cal-status]").forEach((t) => t.classList.remove("active"));
      tab.classList.add("active");
      state.calendarStatusFilter = tab.dataset.calStatus || "";
      renderCalendarView();
    });
  });

  el.btnSpacesViewNew.addEventListener("click", () => openGroupModal());

  el.btnThemeToggle.addEventListener("click", () => {
    const current = document.documentElement.getAttribute("data-theme") === "dark" ? "dark" : "light";
    applyTheme(current === "dark" ? "light" : "dark");
  });

  el.spaceSwitcherBtn.addEventListener("click", () => {
    if (el.spaceSwitcherMenu.classList.contains("hidden")) {
      openSpaceSwitcher();
    } else {
      closeSpaceSwitcher();
    }
  });

  el.spaceSearchInput.addEventListener("input", () => {
    renderSpaceSwitcherOptions(el.spaceSearchInput.value);
  });

  el.spaceSearchInput.addEventListener("keydown", (e) => {
    if (e.key === "Escape") {
      closeSpaceSwitcher();
      el.spaceSwitcherBtn.focus();
    } else if (e.key === "Enter") {
      const firstOption = el.spaceSwitcherList.querySelector("[data-space-id]");
      if (firstOption) {
        e.preventDefault();
        firstOption.click();
      }
    }
  });

  // --- Auth Flow (Login / Register / Logout) & Bootstrap ---

  function setAuthMode(mode) {
    const isRegister = mode === "register";
    el.tabAuthLogin.classList.toggle("active", !isRegister);
    el.tabAuthLogin.setAttribute("aria-selected", String(!isRegister));
    el.tabAuthRegister.classList.toggle("active", isRegister);
    el.tabAuthRegister.setAttribute("aria-selected", String(isRegister));
    el.loginForm.classList.toggle("hidden", isRegister);
    el.registerForm.classList.toggle("hidden", !isRegister);
    el.authErrorBanner.classList.add("hidden");
  }

  function updateRegistrationPasswordFeedback() {
    const password = el.registerPassword.value;
    const hasLength = password.length >= 8;
    const hasSpecial = /[\p{P}\p{S}]/u.test(password);
    el.registerPasswordChecklist.querySelector('[data-password-rule="length"]').classList.toggle("is-valid", hasLength);
    el.registerPasswordChecklist.querySelector('[data-password-rule="special"]').classList.toggle("is-valid", hasSpecial);
    const confirmation = el.registerConfirmPassword.value;
    el.registerConfirmFeedback.textContent = confirmation
      ? (confirmation === password ? "Passwords match." : "Passwords do not match.")
      : "";
    el.registerConfirmFeedback.classList.toggle("is-valid", Boolean(confirmation) && confirmation === password);
  }

  function wirePasswordVisibility(root = document) {
    root.querySelectorAll("[data-toggle-password]").forEach((button) => {
      button.addEventListener("click", () => {
        const input = root.querySelector(`#${button.dataset.togglePassword}`);
        if (!input) return;
        const reveal = input.type === "password";
        input.type = reveal ? "text" : "password";
        const path = button.querySelector("path");
        if (path) {
          path.setAttribute("d", reveal
            ? "M3 3l18 18M10.6 10.6a2 2 0 0 0 2.8 2.8M9.9 5.2A10.7 10.7 0 0 1 12 5c6.5 0 10 7 10 7a17 17 0 0 1-3.1 3.8M6.2 6.2C3.5 8 2 12 2 12s3.5 7 10 7c1.6 0 3-.4 4.2-1"
            : "M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12Zm10-3a3 3 0 1 0 0 6 3 3 0 0 0 0-6Z");
        }
        button.setAttribute("aria-label", `${reveal ? "Hide" : "Show"} password`);
        button.setAttribute("aria-pressed", String(reveal));
      });
    });
  }

  function startFirstSignInTutorial(replay = false) {
    if (!state.currentUser) return;
    if (state.tutorialCleanup) state.tutorialCleanup();
    const storageKey = `gatedtask.tutorial.completed.${state.currentUser.id}`;
    if (!replay && localStorage.getItem(storageKey) === "true") return;

    let stepIndex = 0;
    const overlay = document.createElement("div");
    overlay.className = "tutorial-overlay";
    overlay.setAttribute("role", "dialog");
    overlay.setAttribute("aria-modal", "true");
    overlay.setAttribute("aria-label", "GatedTask workspace walkthrough");
    overlay.innerHTML = `
      <div class="tutorial-shield" data-tutorial-advance></div>
      <div class="tutorial-shield" data-tutorial-advance></div>
      <div class="tutorial-shield" data-tutorial-advance></div>
      <div class="tutorial-shield" data-tutorial-advance></div>
      <div class="tutorial-target-hitarea" data-tutorial-advance></div>
      <div class="tutorial-focus-ring" aria-hidden="true"></div>
      <svg class="tutorial-arrow" aria-hidden="true" viewBox="0 0 100 100" preserveAspectRatio="none">
        <defs><marker id="tutorialArrowHead" markerWidth="8" markerHeight="8" refX="6" refY="3" orient="auto"><path d="M0,0 L0,6 L7,3 z" fill="currentColor"></path></marker></defs>
        <path></path>
      </svg>
      <section class="tutorial-card">
        <div class="tutorial-card-top"><span class="tutorial-step-count"></span><button type="button" class="tutorial-skip">Skip tour</button></div>
        <h2></h2><p></p>
        <div class="tutorial-card-actions"><button type="button" class="btn btn-primary btn-sm tutorial-next">Next</button></div>
      </section>
    `;
    document.body.appendChild(overlay);
    const shields = Array.from(overlay.querySelectorAll(".tutorial-shield"));
    const targetHitArea = overlay.querySelector(".tutorial-target-hitarea");
    const focusRing = overlay.querySelector(".tutorial-focus-ring");
    const arrow = overlay.querySelector(".tutorial-arrow");
    const arrowPath = arrow.querySelector("path:not([fill])");
    const card = overlay.querySelector(".tutorial-card");
    let currentTarget = null;
    let isCardBelowTarget = true;

    const finish = () => {
      localStorage.setItem(storageKey, "true");
      window.removeEventListener("resize", updateLayout);
      window.removeEventListener("scroll", updateLayout, true);
      overlay.remove();
      state.tutorialCleanup = null;
    };
    const advance = () => {
      stepIndex += 1;
      if (stepIndex >= TUTORIAL_STEPS.length) {
        finish();
      } else {
        showStep();
      }
    };
    const updateLayout = () => {
      if (!currentTarget || !currentTarget.isConnected) return;
      const rect = currentTarget.getBoundingClientRect();
      const viewportWidth = document.documentElement.clientWidth;
      const viewportHeight = document.documentElement.clientHeight;
      const padding = 8;
      const left = Math.max(4, rect.left - padding);
      const top = Math.max(4, rect.top - padding);
      const width = Math.min(viewportWidth - left, rect.width + padding * 2);
      const height = Math.min(viewportHeight - top, rect.height + padding * 2);
      const right = left + width;
      const bottom = top + height;
      const areas = [
        { left: 0, top: 0, width: viewportWidth, height: top },
        { left: 0, top, width: left, height },
        { left: right, top, width: Math.max(0, viewportWidth - right), height },
        { left: 0, top: bottom, width: viewportWidth, height: Math.max(0, viewportHeight - bottom) }
      ];
      shields.forEach((shield, index) => {
        const area = areas[index];
        Object.assign(shield.style, {
          left: `${area.left}px`,
          top: `${area.top}px`,
          width: `${area.width}px`,
          height: `${area.height}px`
        });
      });
      Object.assign(targetHitArea.style, {
        left: `${left}px`, top: `${top}px`, width: `${width}px`, height: `${height}px`
      });
      Object.assign(focusRing.style, {
        left: `${left}px`, top: `${top}px`, width: `${width}px`, height: `${height}px`
      });

      const cardRect = card.getBoundingClientRect();
      const cardWidth = cardRect.width;
      const cardHeight = cardRect.height;
      isCardBelowTarget = bottom + cardHeight + 24 <= viewportHeight || top < cardHeight + 24;
      const cardTop = isCardBelowTarget
        ? Math.min(viewportHeight - cardHeight - 12, bottom + 20)
        : Math.max(12, top - cardHeight - 20);
      const cardLeft = Math.min(
        Math.max(12, left + width / 2 - cardWidth / 2),
        Math.max(12, viewportWidth - cardWidth - 12)
      );
      Object.assign(card.style, { left: `${cardLeft}px`, top: `${cardTop}px` });
      const startX = cardLeft + cardWidth / 2;
      const startY = isCardBelowTarget ? cardTop : cardTop + cardHeight;
      const endX = left + width / 2;
      const endY = top + height / 2;
      const controlY = (startY + endY) / 2;
      arrow.setAttribute("viewBox", `0 0 ${viewportWidth} ${viewportHeight}`);
      arrowPath.setAttribute("d", `M ${startX} ${startY} Q ${startX} ${controlY} ${endX} ${endY}`);
    };
    const showStep = async () => {
      const requestedStepIndex = stepIndex;
      const step = TUTORIAL_STEPS[stepIndex];
      if (step.view && state.activeNav !== step.view) {
        switchNavView(step.view);
      }
      if (step.prepareProofReview && !document.querySelector(step.selector)) {
        const selectedTaskId = state.selectedTask?.id;
        for (const task of state.allGroupTasks.filter((item) => item.id !== selectedTaskId)) {
          try {
            await loadTaskDetail(task.id);
          } catch (error) {
            console.error("Unable to load a task while preparing the proof review tutorial step.", error);
            continue;
          }
          if (stepIndex !== requestedStepIndex || document.querySelector(step.selector)) break;
        }
      }
      if (stepIndex !== requestedStepIndex) return;
      currentTarget = document.querySelector(step.selector) ||
        (step.fallbackSelector ? document.querySelector(step.fallbackSelector) : null);
      if (!currentTarget) {
        advance();
        return;
      }
      currentTarget.scrollIntoView({ block: "nearest", inline: "nearest" });
      overlay.querySelector(".tutorial-step-count").textContent = `STEP ${stepIndex + 1} OF ${TUTORIAL_STEPS.length}`;
      card.querySelector("h2").textContent = step.title;
      card.querySelector("p").textContent = step.body;
      card.querySelector(".tutorial-next").textContent = stepIndex === TUTORIAL_STEPS.length - 1 ? "Finish" : "Next";
      requestAnimationFrame(updateLayout);
    };
    const onCardClick = (event) => {
      if (!event.target.closest("button")) advance();
    };
    overlay.querySelectorAll("[data-tutorial-advance]").forEach((item) => item.addEventListener("click", advance));
    overlay.querySelector(".tutorial-next").addEventListener("click", advance);
    overlay.querySelector(".tutorial-skip").addEventListener("click", finish);
    card.addEventListener("click", onCardClick);
    window.addEventListener("resize", updateLayout);
    window.addEventListener("scroll", updateLayout, true);
    state.tutorialCleanup = finish;
    showStep();
  }

  function openSettingsModal() {
    const prefs = getUserPreferences();
    const selectedLeads = new Set(prefs.deadlineLeads.map(Number));
    openModal("Settings", `
      <div class="settings-tabs" role="tablist" aria-label="Settings sections">
        <button type="button" class="settings-tab active" role="tab" aria-selected="true" data-settings-tab="account">Account &amp; Security</button>
        <button type="button" class="settings-tab" role="tab" aria-selected="false" data-settings-tab="appearance">Appearance &amp; Tutorial</button>
        <button type="button" class="settings-tab" role="tab" aria-selected="false" data-settings-tab="notifications">Notifications</button>
        <button type="button" class="settings-tab" role="tab" aria-selected="false" data-settings-tab="calendar">Calendar &amp; Defaults</button>
      </div>
      <section class="settings-panel active" role="tabpanel" data-settings-panel="account">
      <div class="settings-grid">
        <section class="settings-section">
          <h3>Profile details</h3>
          <p class="muted-text">Update the name shown to your team. Your sign-in email stays the same.</p>
          <form id="settingsProfileForm" class="form-stack">
            <label class="field-label">Full name
              <input name="fullName" class="text-input" maxlength="100" required value="${escapeHtml(state.currentUser.fullName)}" />
            </label>
            <label class="field-label">Email
              <input class="text-input" value="${escapeHtml(state.currentUser.email)}" readonly />
            </label>
            <button type="submit" class="btn btn-primary btn-sm">Save profile</button>
          </form>
        </section>

        <section class="settings-section">
          <h3>Password &amp; security</h3>
          <p class="muted-text">Use at least 8 characters and one special character.</p>
          <form id="settingsPasswordForm" class="form-stack">
            <label class="field-label">Current password
              <span class="password-input-wrap"><input id="settingsCurrentPassword" name="currentPassword" type="password" class="text-input" required autocomplete="current-password" /><button class="password-toggle" type="button" data-toggle-password="settingsCurrentPassword" aria-label="Show password" aria-pressed="false"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12Zm10-3a3 3 0 1 0 0 6 3 3 0 0 0 0-6Z" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" /></svg></button></span>
            </label>
            <label class="field-label">New password
              <span class="password-input-wrap"><input id="settingsNewPassword" name="newPassword" type="password" class="text-input" required minlength="8" autocomplete="new-password" /><button class="password-toggle" type="button" data-toggle-password="settingsNewPassword" aria-label="Show password" aria-pressed="false"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12Zm10-3a3 3 0 1 0 0 6 3 3 0 0 0 0-6Z" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" /></svg></button></span>
            </label>
            <ul id="settingsPasswordChecklist" class="password-checklist" aria-live="polite">
              <li data-password-rule="length">8+ characters</li><li data-password-rule="special">At least 1 special character</li>
            </ul>
            <label class="field-label">Confirm new password
              <span class="password-input-wrap"><input id="settingsConfirmPassword" name="confirmPassword" type="password" class="text-input" required minlength="8" autocomplete="new-password" /><button class="password-toggle" type="button" data-toggle-password="settingsConfirmPassword" aria-label="Show password" aria-pressed="false"><svg viewBox="0 0 24 24" aria-hidden="true"><path d="M2 12s3.5-7 10-7 10 7 10 7-3.5 7-10 7S2 12 2 12Zm10-3a3 3 0 1 0 0 6 3 3 0 0 0 0-6Z" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" /></svg></button></span>
            </label>
            <p id="settingsConfirmFeedback" class="password-feedback" aria-live="polite"></p>
            <button type="submit" class="btn btn-secondary btn-sm">Change password</button>
          </form>
        </section>
      </div>
      <div class="settings-session-row">
        <div><strong>Signed-in session</strong><span>${escapeHtml(state.currentUser.email)}</span></div>
        <button id="btnSettingsSignOut" type="button" class="btn btn-secondary btn-sm">Sign out</button>
      </div>
      </section>
      <section class="settings-panel" role="tabpanel" data-settings-panel="notifications">
        <section class="settings-section">
          <h3>Notification preferences</h3>
          <p class="muted-text">Choose when GatedTask reminds you about an approaching deadline.</p>
          <form id="settingsPreferencesForm" class="form-stack">
            <div class="settings-checklist">
              ${SUPPORTED_NOTIFICATION_LEADS.map((hours) => `
                <label><input type="checkbox" name="deadlineLead" value="${hours}" ${selectedLeads.has(hours) ? "checked" : ""} /> ${hours} hour${hours === 1 ? "" : "s"} before</label>
              `).join("")}
            </div>
            <div class="settings-checklist settings-alert-options">
              <label><input type="checkbox" name="notifyComments" ${prefs.notifyComments ? "checked" : ""} /> Teammate review comments</label>
              <label><input type="checkbox" name="notifyVerifications" ${prefs.notifyVerifications ? "checked" : ""} /> Proof verification updates</label>
            </div>
            <button type="submit" class="btn btn-primary btn-sm">Save notification preferences</button>
          </form>
        </section>
      </section>
      <section class="settings-panel" role="tabpanel" data-settings-panel="appearance">
        <div class="settings-section">
          <h3>Appearance</h3>
          <label class="field-label">Theme
            <select id="settingsTheme" class="select-input">
              <option value="light" ${document.documentElement.dataset.theme === "light" ? "selected" : ""}>Light</option>
              <option value="dark" ${document.documentElement.dataset.theme === "dark" ? "selected" : ""}>Dark</option>
            </select>
          </label>
          <label class="field-label">Density
            <select id="settingsDensity" class="select-input">
              <option value="comfortable" ${prefs.density !== "compact" ? "selected" : ""}>Comfortable</option>
              <option value="compact" ${prefs.density === "compact" ? "selected" : ""}>Compact</option>
            </select>
          </label>
          <button id="btnSaveAppearance" type="button" class="btn btn-primary btn-sm">Save appearance</button>
        </div>
        <div class="settings-section">
          <h3>First-sign-in walkthrough</h3>
          <p class="muted-text">Replay the short guided tour of the main workspace controls.</p>
          <button id="btnReplayTutorial" type="button" class="btn btn-secondary btn-sm">Replay First-Sign-In Tutorial</button>
        </div>
      </section>
      <section class="settings-panel" role="tabpanel" data-settings-panel="calendar">
        <div class="settings-section">
          <h3>Calendar &amp; defaults</h3>
          <form id="settingsCalendarForm" class="form-stack">
            <label class="field-label">Open after sign in
              <select name="defaultView" class="select-input">
                <option value="workspace" ${prefs.defaultView !== "calendar" ? "selected" : ""}>Workspace</option>
                <option value="calendar" ${prefs.defaultView === "calendar" ? "selected" : ""}>Calendar</option>
              </select>
            </label>
            <label class="field-label">Date format
              <select name="dateFormat" class="select-input">
                <option value="YYYY-MM-DD" ${prefs.dateFormat !== "MM/DD/YYYY" ? "selected" : ""}>YYYY-MM-DD</option>
                <option value="MM/DD/YYYY" ${prefs.dateFormat === "MM/DD/YYYY" ? "selected" : ""}>MM/DD/YYYY</option>
              </select>
            </label>
            <label class="field-label">Week starts on
              <select name="weekStartsOn" class="select-input">
                <option value="sunday" ${prefs.weekStartsOn !== "monday" ? "selected" : ""}>Sunday</option>
                <option value="monday" ${prefs.weekStartsOn === "monday" ? "selected" : ""}>Monday</option>
              </select>
            </label>
            <button type="submit" class="btn btn-primary btn-sm">Save calendar defaults</button>
          </form>
        </div>
      </section>
    `, (root) => {
      wirePasswordVisibility(root);
      const password = root.querySelector("#settingsNewPassword");
      const confirm = root.querySelector("#settingsConfirmPassword");
      const checklist = root.querySelector("#settingsPasswordChecklist");
      const feedback = root.querySelector("#settingsConfirmFeedback");
      const updatePasswordFeedback = () => {
        checklist.querySelector('[data-password-rule="length"]').classList.toggle("is-valid", password.value.length >= 8);
        checklist.querySelector('[data-password-rule="special"]').classList.toggle("is-valid", /[\p{P}\p{S}]/u.test(password.value));
        feedback.textContent = confirm.value
          ? (confirm.value === password.value ? "Passwords match." : "Passwords do not match.")
          : "";
        feedback.classList.toggle("is-valid", Boolean(confirm.value) && confirm.value === password.value);
      };
      root.querySelectorAll("[data-settings-tab]").forEach((tab) => {
        tab.addEventListener("click", () => {
          root.querySelectorAll("[data-settings-tab]").forEach((candidate) => {
            const active = candidate === tab;
            candidate.classList.toggle("active", active);
            candidate.setAttribute("aria-selected", String(active));
          });
          root.querySelectorAll("[data-settings-panel]").forEach((panel) => {
            panel.classList.toggle("active", panel.dataset.settingsPanel === tab.dataset.settingsTab);
          });
        });
      });
      password.addEventListener("input", updatePasswordFeedback);
      confirm.addEventListener("input", updatePasswordFeedback);

      root.querySelector("#settingsProfileForm").addEventListener("submit", async (event) => {
        event.preventDefault();
        const fullName = new FormData(event.currentTarget).get("fullName");
        try {
          state.currentUser = await apiRequest("/api/auth/profile", {
            method: "PUT",
            body: JSON.stringify({ fullName })
          });
          el.userBadgeAvatar.textContent = state.currentUser.avatarInitials;
          el.userBadgeName.textContent = state.currentUser.fullName;
          showToast("Profile details saved.", "success");
        } catch (error) {
          showToast(error.message, "error");
        }
      });

      root.querySelector("#settingsPasswordForm").addEventListener("submit", async (event) => {
        event.preventDefault();
        const values = new FormData(event.currentTarget);
        const newPassword = String(values.get("newPassword") || "");
        if (newPassword.length < 8 || !/[\p{P}\p{S}]/u.test(newPassword)) {
          feedback.textContent = "Password must be at least 8 characters and contain a special character.";
          feedback.classList.remove("is-valid");
          return;
        }
        if (values.get("confirmPassword") !== values.get("newPassword")) {
          feedback.textContent = "Passwords do not match.";
          feedback.classList.remove("is-valid");
          return;
        }
        try {
          await apiRequest("/api/auth/password", {
            method: "POST",
            body: JSON.stringify({
              currentPassword: values.get("currentPassword"),
              newPassword: values.get("newPassword")
            })
          });
          event.currentTarget.reset();
          updatePasswordFeedback();
          showToast("Password updated.", "success");
        } catch (error) {
          showToast(error.message, "error");
        }
      });

      root.querySelector("#settingsTheme").addEventListener("change", (event) => applyTheme(event.target.value));
      root.querySelector("#btnSaveAppearance").addEventListener("click", () => {
        const saved = saveUserPreferences({
          appearance: root.querySelector("#settingsTheme").value,
          density: root.querySelector("#settingsDensity").value
        });
        applyTheme(saved.appearance);
        applyDensity(saved.density);
        showToast("Appearance saved.", "success");
      });
      root.querySelector("#btnReplayTutorial").addEventListener("click", () => {
        closeModal();
        startFirstSignInTutorial(true);
      });
      root.querySelector("#btnSettingsSignOut").addEventListener("click", () => el.btnLogout.click());

      root.querySelector("#settingsPreferencesForm").addEventListener("submit", (event) => {
        event.preventDefault();
        const values = new FormData(event.currentTarget);
        const deadlineLeads = values.getAll("deadlineLead").map(Number);
        saveUserPreferences({
          deadlineLeads,
          notifyComments: values.has("notifyComments"),
          notifyVerifications: values.has("notifyVerifications")
        });
        refreshDeadlineNotifications();
        renderNotifications();
        showToast("Notification preferences saved.", "success");
      });
      root.querySelector("#settingsCalendarForm").addEventListener("submit", (event) => {
        event.preventDefault();
        const values = new FormData(event.currentTarget);
        saveUserPreferences({
          defaultView: values.get("defaultView"),
          dateFormat: values.get("dateFormat"),
          weekStartsOn: values.get("weekStartsOn")
        });
        updateDateFormatInputs();
        if (state.activeNav === "calendar") renderCalendarView();
        showToast("Calendar defaults saved.", "success");
      });
    }, "wide");
  }

  function showAuthScreen(mode = "login") {
    if (state.tutorialCleanup) state.tutorialCleanup();
    if (state.notificationTimer) {
      clearInterval(state.notificationTimer);
      state.notificationTimer = null;
    }
    state.currentUser = null;
    state.selectedActorId = null;
    el.appShell.classList.add("hidden");
    el.authScreen.classList.remove("hidden");
    setAuthMode(mode);
  }

  async function enterWorkspace(user) {
    state.currentUser = user;
    const preferences = getUserPreferences();
    if (preferences.appearance === "light" || preferences.appearance === "dark") {
      applyTheme(preferences.appearance);
    }
    el.userBadgeAvatar.textContent = user.avatarInitials || "GT";
    el.userBadgeName.textContent = user.fullName || user.email;
    applyDensity(preferences.density);
    updateDateFormatInputs();
    await loadGroups();
    el.authScreen.classList.add("hidden");
    el.appShell.classList.remove("hidden");
    switchNavView(preferences.defaultView === "calendar" ? "calendar" : "workspace");
    startFirstSignInTutorial();
    startNotificationPolling();
  }

  async function bootstrapWorkspace() {
    try {
      const user = await apiRequest("/api/auth/me");
      await enterWorkspace(user);
    } catch (err) {
      showAuthScreen("login");
      if (err.status !== 401) {
        el.authErrorBanner.textContent = `Unable to load your workspace. Check the connection and try again. ${err.message}`;
        el.authErrorBanner.classList.remove("hidden");
      }
    }
  }

  [el.tabAuthLogin, el.tabAuthRegister].forEach((btn) => {
    btn.addEventListener("click", () => setAuthMode(btn.dataset.authTab));
  });
  wirePasswordVisibility(document);
  el.registerPassword.addEventListener("input", updateRegistrationPasswordFeedback);
  el.registerConfirmPassword.addEventListener("input", updateRegistrationPasswordFeedback);

  el.btnAuthThemeToggle.addEventListener("click", () => {
    const current = document.documentElement.getAttribute("data-theme") === "dark" ? "dark" : "light";
    applyTheme(current === "dark" ? "light" : "dark");
  });

  el.btnFillDemoLogin.addEventListener("click", () => {
    el.loginEmail.value = "maya.lin@university.edu";
    el.loginPassword.value = "Password123!";
  });

  el.loginForm.addEventListener("submit", async (e) => {
    e.preventDefault();
    el.authErrorBanner.classList.add("hidden");
    const fd = new FormData(e.target);
    try {
      const user = await apiRequest("/api/auth/login", {
        method: "POST",
        body: JSON.stringify({ email: fd.get("email"), password: fd.get("password") })
      });
      el.loginForm.reset();
      await enterWorkspace(user);
    } catch (err) {
      el.authErrorBanner.textContent = err.message;
      el.authErrorBanner.classList.remove("hidden");
    }
  });

  el.registerForm.addEventListener("submit", async (e) => {
    e.preventDefault();
    el.authErrorBanner.classList.add("hidden");
    const fd = new FormData(e.target);
    if (String(fd.get("password")) !== String(fd.get("confirmPassword"))) {
      el.authErrorBanner.textContent = "Passwords do not match.";
      el.authErrorBanner.classList.remove("hidden");
      return;
    }
    if (String(fd.get("password")).length < 8 || !/[\p{P}\p{S}]/u.test(String(fd.get("password")))) {
      el.authErrorBanner.textContent = "Password must be at least 8 characters and contain a special character.";
      el.authErrorBanner.classList.remove("hidden");
      return;
    }
    try {
      const user = await apiRequest("/api/auth/register", {
        method: "POST",
        body: JSON.stringify({
          fullName: fd.get("fullName"),
          email: fd.get("email"),
          password: fd.get("password")
        })
      });
      el.registerForm.reset();
      await enterWorkspace(user);
    } catch (err) {
      el.authErrorBanner.textContent = err.message;
      el.authErrorBanner.classList.remove("hidden");
    }
  });

  el.btnNotifications.addEventListener("click", () => {
    const opening = el.notificationsMenu.classList.contains("hidden");
    el.notificationsMenu.classList.toggle("hidden", !opening);
    el.btnNotifications.setAttribute("aria-expanded", String(opening));
  });
  el.btnMarkNotificationsRead.addEventListener("click", () => {
    state.notifications.forEach((notification) => { notification.read = true; });
    saveNotifications();
    renderNotifications();
  });
  el.btnAccountMenu.addEventListener("click", () => {
    const opening = el.accountDropdown.classList.contains("hidden");
    el.accountDropdown.classList.toggle("hidden", !opening);
    el.btnAccountMenu.setAttribute("aria-expanded", String(opening));
  });
  el.btnSettings.addEventListener("click", () => {
    el.accountDropdown.classList.add("hidden");
    el.btnAccountMenu.setAttribute("aria-expanded", "false");
    openSettingsModal();
  });
  el.btnLogout.addEventListener("click", async () => {
    el.accountDropdown.classList.add("hidden");
    el.btnAccountMenu.setAttribute("aria-expanded", "false");
    try {
      await apiRequest("/api/auth/logout", { method: "POST" });
    } catch {
      // Clear local session state even if server already expired cookie.
    }
    showAuthScreen("login");
  });

  document.addEventListener("click", (e) => {
    if (!el.spaceSwitcher.contains(e.target)) {
      closeSpaceSwitcher();
    }
    if (!el.accountMenu.contains(e.target)) {
      el.accountDropdown.classList.add("hidden");
      el.btnAccountMenu.setAttribute("aria-expanded", "false");
    }
    if (!e.target.closest(".notification-control")) {
      el.notificationsMenu.classList.add("hidden");
      el.btnNotifications.setAttribute("aria-expanded", "false");
    }
  });

  el.activityFilterBar.querySelectorAll("[data-activity-filter]").forEach((tab) => {
    tab.addEventListener("click", () => {
      el.activityFilterBar.querySelectorAll("[data-activity-filter]").forEach((t) => t.classList.remove("active"));
      tab.classList.add("active");
      state.activityFilter = tab.dataset.activityFilter || "all";
      if (state.selectedTask) renderTimeline(state.selectedTask);
    });
  });

  el.statusFilterBar.querySelectorAll(".filter-tab").forEach((tab) => {
    tab.addEventListener("click", async () => {
      el.statusFilterBar.querySelectorAll(".filter-tab").forEach((t) => t.classList.remove("active"));
      tab.classList.add("active");
      state.statusFilter = tab.dataset.status || "";
      await loadTasksForSelectedGroup();
    });
  });

  document.getElementById("btnNewGroup").addEventListener("click", () => openGroupModal());
  document.getElementById("btnEditGroup").addEventListener("click", () => {
    const group = getActiveGroup();
    if (group) openGroupModal(group);
  });

  document.getElementById("btnDeleteGroup").addEventListener("click", async () => {
    const group = getActiveGroup();
    if (!group) return;
    if (!confirm(`Delete space '${group.name}' and all its tasks?`)) return;
    try {
      await apiRequest(`/api/groups/${group.id}`, { method: "DELETE" });
      showToast("Space deleted.", "success");
      await loadGroups();
    } catch (err) {
      showToast(err.message, "error");
    }
  });

  document.getElementById("btnAddMember").addEventListener("click", () => {
    const group = getActiveGroup();
    if (group) openAddMemberModal(group);
  });

  document.getElementById("btnNewTask").addEventListener("click", () => {
    const group = getActiveGroup();
    if (group) openTaskModal(group);
  });

  document.getElementById("btnEditTask").addEventListener("click", () => {
    const group = getActiveGroup();
    if (group && state.selectedTask) openTaskModal(group, state.selectedTask);
  });

  document.getElementById("btnDeleteTask").addEventListener("click", async () => {
    const task = state.selectedTask;
    if (!task) return;
    if (!confirm(`Delete task #${task.taskNumber} '${task.title}'?`)) return;
    try {
      await apiRequest(`/api/tasks/${task.id}`, { method: "DELETE" });
      showToast("Task deleted.", "success");
      state.selectedTask = null;
      await loadTasksForSelectedGroup();
    } catch (err) {
      showToast(err.message, "error");
    }
  });

  document.getElementById("btnAddRequirement").addEventListener("click", () => {
    if (state.selectedTask) openAddRequirementModal(state.selectedTask);
  });

  document.getElementById("btnDismissBlocker").addEventListener("click", () => {
    el.blockerAlert.classList.add("hidden");
  });

  el.taskStatusSelect.addEventListener("change", (e) => {
    if (e.target.value) {
      transitionSelectedTask(e.target.value);
    }
  });

  el.btnMarkCompleted.addEventListener("click", () => {
    transitionSelectedTask("Completed");
  });

  el.timelineNoteForm.addEventListener("submit", async (e) => {
    e.preventDefault();
    const task = state.selectedTask;
    const summary = el.timelineNoteInput.value.trim();
    if (!task || !summary) return;

    try {
      await apiRequest(`/api/tasks/${task.id}/timeline`, {
        method: "POST",
        body: JSON.stringify({ summary, actorMemberId: state.selectedActorId || null })
      });
      el.timelineNoteInput.value = "";
      showToast("Note posted.", "success");
      await loadTaskDetail(task.id);
    } catch (err) {
      showToast(err.message, "error");
    }
  });

  document.getElementById("btnCloseModal").addEventListener("click", closeModal);
  el.modalBackdrop.addEventListener("click", (e) => {
    if (e.target === el.modalBackdrop) closeModal();
  });

  el.btnCloseThreadDrawer.addEventListener("click", closeThreadDrawer);
  el.threadDrawerBackdrop.addEventListener("click", (e) => {
    if (e.target === el.threadDrawerBackdrop) closeThreadDrawer();
  });

  el.btnCloseInlinePreview.addEventListener("click", closeInlinePreview);
  el.inlinePreviewBackdrop.addEventListener("click", (e) => {
    if (e.target === el.inlinePreviewBackdrop) closeInlinePreview();
  });

  document.addEventListener("keydown", (e) => {
    if (e.key !== "Escape") return;
    if (!el.inlinePreviewBackdrop.classList.contains("hidden")) {
      closeInlinePreview();
    } else if (!el.threadDrawerBackdrop.classList.contains("hidden")) {
      closeThreadDrawer();
    } else if (!el.modalBackdrop.classList.contains("hidden")) {
      closeModal();
    }
  });

  initializeCalendarSelectors();
  initTheme();
  bootstrapWorkspace();
})();
