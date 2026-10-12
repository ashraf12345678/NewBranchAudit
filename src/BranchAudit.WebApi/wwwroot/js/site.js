// رقيب (BranchAudit) — small UI helpers for the dark/light theme layout.
// Lucide icons are loaded via CDN in Views/Shared/_Layout.cshtml; this
// renders them once the page (and its Razor-generated <i data-lucide="...">
// tags) is in the DOM.
document.addEventListener('DOMContentLoaded', function () {
    if (window.lucide) {
        lucide.createIcons();
    }

    // --- Dark/light theme toggle (2026-10-12, theme v2) ---------------------------
    // html.dark is set before first paint by Views/Shared/_ThemeHead.cshtml (localStorage
    // "raqib-theme", else prefers-color-scheme). The button flips the class, saves the choice and
    // swaps its label: in light it offers «الوضع الداكن» (moon), in dark «الوضع الفاتح» (sun).
    // Pages that draw charts listen for the "raqib:themechange" event (or observe html's class).
    var themeToggle = document.getElementById('theme-toggle');
    function syncThemeLabel() {
        if (!themeToggle) return;
        var dark = document.documentElement.classList.contains('dark');
        var label = dark ? themeToggle.getAttribute('data-label-light') : themeToggle.getAttribute('data-label-dark');
        if (label) { themeToggle.setAttribute('aria-label', label); themeToggle.setAttribute('title', label); }
    }
    if (themeToggle) {
        syncThemeLabel();
        themeToggle.addEventListener('click', function () {
            var dark = document.documentElement.classList.toggle('dark');
            try { localStorage.setItem('raqib-theme', dark ? 'dark' : 'light'); } catch (e) { /* storage unavailable */ }
            syncThemeLabel();
            document.dispatchEvent(new CustomEvent('raqib:themechange', { detail: { dark: dark } }));
        });
    }

    // --- Header dropdowns (notifications bell, 2026-09-26) ------------------------
    // Markup: [data-dropdown] > [data-dropdown-toggle] + [data-dropdown-panel hidden].
    // Click toggles; a click outside or Escape closes. No polling — contents are
    // rendered by the server on each page load.
    var dropdowns = document.querySelectorAll('[data-dropdown]');
    function closeDropdown(d) {
        var p = d.querySelector('[data-dropdown-panel]');
        var b = d.querySelector('[data-dropdown-toggle]');
        if (p) p.hidden = true;
        if (b) b.setAttribute('aria-expanded', 'false');
    }
    dropdowns.forEach(function (d) {
        var btn = d.querySelector('[data-dropdown-toggle]');
        var panel = d.querySelector('[data-dropdown-panel]');
        if (!btn || !panel) return;
        btn.addEventListener('click', function (e) {
            e.stopPropagation();
            var willOpen = panel.hidden;
            dropdowns.forEach(closeDropdown);
            panel.hidden = !willOpen;
            btn.setAttribute('aria-expanded', willOpen ? 'true' : 'false');
        });
    });
    document.addEventListener('click', function (e) {
        dropdowns.forEach(function (d) { if (!d.contains(e.target)) closeDropdown(d); });
    });
    document.addEventListener('keydown', function (e) {
        if (e.key === 'Escape') dropdowns.forEach(closeDropdown);
    });

    // --- Off-canvas mobile sidebar ------------------------------------------------
    var toggle = document.getElementById('sidebar-toggle');
    var sidebar = document.getElementById('sidebar');
    var backdrop = document.getElementById('sidebar-backdrop');

    function closeSidebar() {
        if (sidebar) sidebar.classList.remove('sidebar-open');
        if (backdrop) backdrop.classList.remove('sidebar-open');
    }
    function openSidebar() {
        if (sidebar) sidebar.classList.add('sidebar-open');
        if (backdrop) backdrop.classList.add('sidebar-open');
    }

    if (toggle && sidebar) {
        toggle.addEventListener('click', function () {
            var isOpen = sidebar.classList.contains('sidebar-open');
            if (isOpen) closeSidebar(); else openSidebar();
        });
    }
    if (backdrop) {
        backdrop.addEventListener('click', closeSidebar);
    }
    document.addEventListener('keydown', function (e) {
        if (e.key === 'Escape') closeSidebar();
    });
    // --- Desktop icon rail (2026-09-30 hid the sidebar; 2026-10-07: 72px icon rail), remembered across pages ---
    var root = document.documentElement;
    var desktopMq = window.matchMedia('(min-width: 768px)');
    function isRail() { return root.classList.contains('sidebar-collapsed') && desktopMq.matches; }
    var collapseBtn = document.getElementById('sidebar-collapse');
    function labelCollapseBtn() {
        if (!collapseBtn) return;
        var text = collapseBtn.getAttribute(root.classList.contains('sidebar-collapsed') ? 'data-label-expand' : 'data-label-collapse');
        if (text) { collapseBtn.setAttribute('aria-label', text); collapseBtn.setAttribute('title', text); }
    }
    function setSidebarCollapsed(collapsed) {
        root.classList.toggle('sidebar-collapsed', collapsed);
        try { localStorage.setItem('sidebar', collapsed ? 'collapsed' : 'open'); } catch (e) { /* storage unavailable */ }
        closeFlyouts();
        syncGroupsAria();
        labelCollapseBtn();
    }
    var expandBtn = document.getElementById('sidebar-expand');
    if (collapseBtn) collapseBtn.addEventListener('click', function () { setSidebarCollapsed(!root.classList.contains('sidebar-collapsed')); });
    if (expandBtn) expandBtn.addEventListener('click', function () { setSidebarCollapsed(false); });

    // --- Grouped sidebar (2026-10-07, _SidebarNav.cshtml) ---------------------------
    // Accordion: one group open at a time — opening a group closes the others (both animate), clicking
    // the open group's header closes it. The last opened group is remembered (localStorage
    // "sidebar-group") for pages outside every group; closing it forgets it.
    // Icon rail: the same button opens a flyout (the group's panel, position: fixed) instead.
    var groups = Array.prototype.slice.call(document.querySelectorAll('[data-nav-group]'));
    function saveLastGroup(key) {
        try {
            if (key) localStorage.setItem('sidebar-group', key); else localStorage.removeItem('sidebar-group');
        } catch (e) { /* storage unavailable */ }
    }
    function syncGroupsAria() {
        groups.forEach(function (g) {
            var btn = g.querySelector('.side-group-btn');
            var expanded = isRail() ? g.classList.contains('fly-open') : g.getAttribute('data-open') === 'true';
            btn.setAttribute('aria-expanded', expanded ? 'true' : 'false');
        });
    }
    function closeFlyouts(except) {
        groups.forEach(function (g) {
            if (g !== except && g.classList.contains('fly-open')) {
                g.classList.remove('fly-open');
                g.querySelector('.side-group-btn').setAttribute('aria-expanded', isRail() ? 'false' : g.getAttribute('data-open'));
            }
        });
    }
    function openFlyout(g, focusFirst) {
        var btn = g.querySelector('.side-group-btn');
        var rect = btn.getBoundingClientRect();
        var panel = g.querySelector('.side-group-panel');
        g.classList.add('fly-open');
        // align with the header, but keep the whole flyout on screen
        var top = Math.max(12, Math.min(rect.top - 6, window.innerHeight - panel.offsetHeight - 12));
        panel.style.setProperty('--fly-top', top + 'px');
        btn.setAttribute('aria-expanded', 'true');
        if (focusFirst) { var first = panel.querySelector('a'); if (first) first.focus(); }
    }
    groups.forEach(function (g) {
        var btn = g.querySelector('.side-group-btn');
        btn.addEventListener('click', function (e) {
            if (isRail()) {
                var opening = !g.classList.contains('fly-open');
                closeFlyouts(g);
                if (opening) openFlyout(g, e.detail === 0); else { g.classList.remove('fly-open'); btn.setAttribute('aria-expanded', 'false'); }
                return;
            }
            var open = g.getAttribute('data-open') !== 'true';
            groups.forEach(function (other) {
                var otherOpen = other === g && open;
                other.setAttribute('data-open', otherOpen ? 'true' : 'false');
                other.querySelector('.side-group-btn').setAttribute('aria-expanded', otherOpen ? 'true' : 'false');
            });
            saveLastGroup(open ? g.getAttribute('data-nav-group') : null);
        });
        // keyboard: leaving the flyout closes it
        g.addEventListener('focusout', function (e) {
            if (isRail() && g.classList.contains('fly-open') && !g.contains(e.relatedTarget)) closeFlyouts();
        });
    });
    document.addEventListener('click', function (e) {
        if (!e.target.closest || !e.target.closest('[data-nav-group]')) closeFlyouts();
    });
    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Escape') return;
        var openGroup = groups.filter(function (g) { return g.classList.contains('fly-open'); })[0];
        if (openGroup) { closeFlyouts(); openGroup.querySelector('.side-group-btn').focus(); }
    });
    window.addEventListener('resize', function () { closeFlyouts(); });
    if (desktopMq.addEventListener) desktopMq.addEventListener('change', function () { closeFlyouts(); syncGroupsAria(); });
    syncGroupsAria();
    labelCollapseBtn();
    // transitions only after the remembered state has been applied (no animation on page load)
    var tree = document.querySelector('[data-side-tree]');
    if (tree) requestAnimationFrame(function () { requestAnimationFrame(function () { tree.classList.remove('no-anim'); }); });

    // Close the off-canvas sidebar automatically after following a nav link
    // on mobile, so it doesn't stay open over the next page.
    if (sidebar) {
        sidebar.querySelectorAll('a').forEach(function (link) {
            link.addEventListener('click', closeSidebar);
        });
    }

    // Optional: fire a toast automatically if the layout was rendered with
    // TempData-driven success/error messages (data-toast-* attributes on
    // <body>). No controller sets these yet, so this is a no-op today —
    // wire it up later by setting TempData["ToastSuccess"] / ["ToastError"].
    var successMessage = document.body.getAttribute('data-toast-success');
    var errorMessage = document.body.getAttribute('data-toast-error');
    if (successMessage) showToast(successMessage, 'success');
    if (errorMessage) showToast(errorMessage, 'error');
});

// Lightweight toast notification, styled to match the active theme.
function showToast(message, type) {
    type = type || 'info';
    var container = document.getElementById('toast-container');
    if (!container) return;

    var palette = {
        success: 'bg-[rgb(var(--rgb-success-bg))] border-[rgb(var(--rgb-success-border))] text-[rgb(var(--rgb-success-text))]',
        error: 'alert-danger',
        info: 'bg-[rgb(var(--rgb-surface))] border-[rgb(var(--rgb-border-strong))] text-[rgb(var(--rgb-text-primary))]'
    };
    var icon = type === 'success' ? 'check-circle-2' : (type === 'error' ? 'alert-circle' : 'info');

    var toast = document.createElement('div');
    toast.className = 'toast-enter px-4 py-3 rounded-xl border text-xs font-semibold shadow-2xl flex items-center gap-2 pointer-events-auto ' + (palette[type] || palette.info);

    var iconEl = document.createElement('i');
    iconEl.setAttribute('data-lucide', icon);
    iconEl.className = 'w-4 h-4';

    var textEl = document.createElement('span');
    textEl.textContent = message;

    toast.appendChild(iconEl);
    toast.appendChild(textEl);
    container.appendChild(toast);

    if (window.lucide) lucide.createIcons();
    setTimeout(function () { toast.remove(); }, 4000);
}
