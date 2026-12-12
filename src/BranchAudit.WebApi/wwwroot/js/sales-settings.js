// 2026-10-21: «إعدادات المبيعات» — opens the add / edit drawer and fills it from the row's data-* attributes.
// The server validates everything (SalesSettingsController.SaveApp); a failed save re-renders the page with the drawer open.
(function () {
    'use strict';
    var drawer = document.getElementById('sl-app-drawer');
    if (!drawer) return;
    if (drawer.parentElement !== document.body) document.body.appendChild(drawer);
    var title = drawer.querySelector('#sl-app-drawer-title');
    var lastFocus = null;

    function field(name) { return drawer.querySelectorAll('[data-sl-f="' + name + '"]'); }
    function set(name, value) { field(name).forEach(function (el) { el.value = value == null ? '' : value; }); }

    function open(data) {
        lastFocus = document.activeElement;
        var errors = drawer.querySelector('.sl-errors');
        if (errors) errors.remove();
        set('id', data.id);
        set('nameAr', data.nameAr);
        set('nameEn', data.nameEn);
        set('rate', data.rate);
        set('cycle', data.cycle || 'Weekly');
        var from = field('from')[0];
        if (from) from.value = from.dataset.today;
        field('color').forEach(function (r) { r.checked = r.value === (data.color || 'orange'); });
        title.textContent = data.id ? title.dataset.slTitleEdit : title.dataset.slTitleNew;
        drawer.hidden = false;
        var first = field('nameAr')[0];
        if (first) first.focus();
    }

    function close() {
        drawer.hidden = true;
        if (lastFocus && lastFocus.focus) lastFocus.focus();
    }

    document.addEventListener('click', function (e) {
        var t = e.target;
        if (t.closest('[data-sl-app-new]')) { open({}); return; }
        var edit = t.closest('[data-sl-app-edit]');
        if (edit) {
            open({ id: edit.dataset.id, nameAr: edit.dataset.nameAr, nameEn: edit.dataset.nameEn, rate: edit.dataset.rate, color: edit.dataset.color, cycle: edit.dataset.cycle });
            return;
        }
        if (t.closest('[data-sl-drawer-close]')) close();
    });
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape' && !drawer.hidden) close(); });
})();
