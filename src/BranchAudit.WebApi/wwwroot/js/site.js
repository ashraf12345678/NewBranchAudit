// BranchAudit — small UI helpers for the dark theme layout.
// Lucide icons are loaded via CDN in Views/Shared/_Layout.cshtml; this
// renders them once the page (and its Razor-generated <i data-lucide="...">
// tags) is in the DOM.
document.addEventListener('DOMContentLoaded', function () {
    if (window.lucide) {
        lucide.createIcons();
    }

    var toggle = document.getElementById('sidebar-toggle');
    var sidebar = document.getElementById('sidebar');
    if (toggle && sidebar) {
        toggle.addEventListener('click', function () {
            sidebar.classList.toggle('hidden');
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

// Lightweight toast notification, styled to match the dark theme.
function showToast(message, type) {
    type = type || 'info';
    var container = document.getElementById('toast-container');
    if (!container) return;

    var palette = {
        success: 'bg-emerald-950 border-emerald-700 text-emerald-200',
        error: 'bg-red-950 border-red-700 text-red-200',
        info: 'bg-slate-900 border-slate-700 text-slate-200'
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
