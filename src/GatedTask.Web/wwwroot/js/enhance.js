/* ==========================================================================
   GatedTask — UI Enhancement Layer (interactions)
   Standalone: does not touch app.js internals. It only reads the DOM that
   app.js renders and adds visual feedback on top.
   ========================================================================== */
(function () {
  "use strict";

  const prefersReducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
  const $ = (sel, root = document) => root.querySelector(sel);

  /* ---------- 1. Scroll progress bar ---------- */
  function initScrollBar() {
    const bar = document.createElement("div");
    bar.id = "gtScrollBar";
    document.body.appendChild(bar);
    let ticking = false;
    const update = () => {
      const h = document.documentElement;
      const max = h.scrollHeight - h.clientHeight;
      bar.style.transform = `scaleX(${max > 0 ? Math.min(1, h.scrollTop / max) : 0})`;
      ticking = false;
    };
    window.addEventListener("scroll", () => {
      if (!ticking) { ticking = true; requestAnimationFrame(update); }
    }, { passive: true });
  }

  /* ---------- 4. Circular gate-progress ring ---------- */
  function initGateRing() {
    const bar = $("#gateBanner");
    const summary = $("#gateCountSummary");
    if (!bar || !summary) return;

    const ring = document.createElement("div");
    ring.className = "gt-ring";
    ring.setAttribute("aria-hidden", "true");
    ring.innerHTML = "<span>0%</span>";
    bar.insertBefore(ring, bar.firstChild);

    const update = () => {
      const m = /(\d+)\s*\/\s*(\d+)/.exec(summary.textContent || "");
      let pct = 100;
      if (m) {
        const done = parseInt(m[1], 10);
        const total = parseInt(m[2], 10);
        pct = total === 0 ? 100 : Math.round((done / total) * 100);
      }
      ring.style.setProperty("--p", pct);
      ring.firstChild.textContent = `${pct}%`;
    };

    new MutationObserver(update).observe(summary, { childList: true, characterData: true, subtree: true });
    update();
  }

  /* ---------- 5. Confetti when a task becomes Completed ---------- */
  function launchConfetti() {
    if (prefersReducedMotion) return;
    let canvas = $("#gtConfetti");
    if (!canvas) {
      canvas = document.createElement("canvas");
      canvas.id = "gtConfetti";
      document.body.appendChild(canvas);
    }
    const ctx = canvas.getContext("2d");
    const dpr = window.devicePixelRatio || 1;
    canvas.width = window.innerWidth * dpr;
    canvas.height = window.innerHeight * dpr;
    ctx.scale(dpr, dpr);

    const colors = ["#4f46e5", "#818cf8", "#16a34a", "#f59e0b", "#e4e4e7"];
    const W = window.innerWidth;
    const H = window.innerHeight;
    const pieces = Array.from({ length: 90 }, () => ({
      x: W / 2 + (Math.random() - 0.5) * 120,
      y: H * 0.35,
      vx: (Math.random() - 0.5) * 16,
      vy: Math.random() * -14 - 4,
      size: Math.random() * 7 + 4,
      rot: Math.random() * Math.PI,
      vr: (Math.random() - 0.5) * 0.4,
      color: colors[(Math.random() * colors.length) | 0],
      round: Math.random() > 0.6
    }));

    const start = performance.now();
    (function frame(now) {
      const t = now - start;
      ctx.clearRect(0, 0, W, H);
      pieces.forEach((p) => {
        p.vy += 0.36;
        p.vx *= 0.992;
        p.x += p.vx;
        p.y += p.vy;
        p.rot += p.vr;
        ctx.save();
        ctx.globalAlpha = Math.max(0, 1 - t / 2800);
        ctx.translate(p.x, p.y);
        ctx.rotate(p.rot);
        ctx.fillStyle = p.color;
        if (p.round) {
          ctx.beginPath();
          ctx.arc(0, 0, p.size / 2, 0, Math.PI * 2);
          ctx.fill();
        } else {
          ctx.fillRect(-p.size / 2, -p.size / 4, p.size, p.size / 2);
        }
        ctx.restore();
      });
      if (t < 2800) requestAnimationFrame(frame);
      else ctx.clearRect(0, 0, W, H);
    })(start);
  }

  function initCompletionCelebration() {
    const title = $("#gateBannerTitle");
    const taskNo = $("#detailTaskNumber");
    if (!title) return;
    let lastTitle = title.textContent;
    let lastTask = taskNo ? taskNo.textContent : "";

    new MutationObserver(() => {
      const now = title.textContent;
      const currentTask = taskNo ? taskNo.textContent : "";
      // Celebrate only when the SAME task flips into "completed" (not when merely opening a finished task).
      if (now === "Task completed" && lastTitle !== "Task completed" && currentTask === lastTask) {
        launchConfetti();
      }
      lastTitle = now;
      lastTask = currentTask;
    }).observe(title, { childList: true, characterData: true, subtree: true });
  }

  /* ---------- 6. Keyboard shortcuts + help sheet ---------- */
  function initShortcuts() {
    const btn = document.createElement("button");
    btn.id = "gtHelpBtn";
    btn.type = "button";
    btn.title = "Keyboard shortcuts (?)";
    btn.setAttribute("aria-label", "Show keyboard shortcuts");
    btn.textContent = "?";
    document.body.appendChild(btn);

    const sheet = document.createElement("div");
    sheet.id = "gtShortcuts";
    sheet.setAttribute("role", "dialog");
    sheet.setAttribute("aria-modal", "true");
    sheet.setAttribute("aria-label", "Keyboard shortcuts");
    sheet.innerHTML = `
      <div class="gt-sheet">
        <h3>Keyboard shortcuts</h3>
        <dl>
          <dt><kbd class="gt-key">N</kbd></dt><dd>New task</dd>
          <dt><kbd class="gt-key">S</kbd></dt><dd>New space</dd>
          <dt><kbd class="gt-key">/</kbd></dt><dd>Open space switcher</dd>
          <dt><kbd class="gt-key">1</kbd> <kbd class="gt-key">2</kbd> <kbd class="gt-key">3</kbd></dt><dd>Workspace · Calendar · Spaces</dd>
          <dt><kbd class="gt-key">T</kbd></dt><dd>Toggle dark / light</dd>
          <dt><kbd class="gt-key">?</kbd></dt><dd>Show / hide this sheet</dd>
          <dt><kbd class="gt-key">Esc</kbd></dt><dd>Close dialogs</dd>
        </dl>
      </div>`;
    document.body.appendChild(sheet);

    const toggle = (open) => sheet.classList.toggle("open", open);
    btn.addEventListener("click", () => toggle(true));
    sheet.addEventListener("click", (e) => { if (e.target === sheet) toggle(false); });

    const click = (id) => { const el = document.getElementById(id); if (el && !el.disabled) el.click(); };

    document.addEventListener("keydown", (e) => {
      if (e.key === "Escape" && sheet.classList.contains("open")) { toggle(false); return; }
      if (e.metaKey || e.ctrlKey || e.altKey) return;

      const t = e.target;
      const typing = t && (t.isContentEditable || /^(INPUT|TEXTAREA|SELECT)$/.test(t.tagName));
      if (typing) return;

      const shell = $(".app-shell");
      if (!shell || shell.classList.contains("hidden")) return;
      const modalOpen = ["modalBackdrop", "threadDrawerBackdrop", "inlinePreviewBackdrop"]
        .some((id) => { const el = document.getElementById(id); return el && !el.classList.contains("hidden"); });

      switch (e.key) {
        case "?": e.preventDefault(); toggle(!sheet.classList.contains("open")); break;
        case "n": case "N": if (!modalOpen) { e.preventDefault(); click("btnNewTask"); } break;
        case "s": case "S": if (!modalOpen) { e.preventDefault(); click("btnNewGroup"); } break;
        case "t": case "T": e.preventDefault(); click("btnThemeToggle"); break;
        case "1": if (!modalOpen) click("navWorkspace"); break;
        case "2": if (!modalOpen) click("navCalendar"); break;
        case "3": if (!modalOpen) click("navSpaces"); break;
        case "/":
          if (!modalOpen) {
            e.preventDefault();
            click("spaceSwitcherBtn");
            setTimeout(() => { const s = document.getElementById("spaceSearchInput"); if (s) s.focus(); }, 60);
          }
          break;
        default: break;
      }
    });
  }

  /* ---------- 8. Animated number tick for count badges ---------- */
  function initCountTick() {
    ["taskCountBadge", "activityCountBadge", "unscheduledCountBadge"].forEach((id) => {
      const el = document.getElementById(id);
      if (!el) return;
      new MutationObserver(() => {
        el.animate(
          [{ transform: "scale(1.5)" }, { transform: "scale(1)" }],
          { duration: 380, easing: "cubic-bezier(0.34,1.56,0.64,1)" }
        );
      }).observe(el, { childList: true, characterData: true, subtree: true });
    });
  }

  function init() {
    initScrollBar();
    initGateRing();
    initCompletionCelebration();
    initShortcuts();
    initCountTick();
  }

  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", init);
  } else {
    init();
  }
})();
