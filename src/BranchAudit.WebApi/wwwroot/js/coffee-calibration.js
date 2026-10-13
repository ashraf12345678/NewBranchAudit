// 2026-10-13: Coffee Calibration — live feedback on Calibrations/Create + Edit (Views/Calibrations/Form.cshtml).
// MIRRORS Application/Calibrations/CalibrationEvaluator for display only; the server recomputes ratio, roast age,
// failing/warning fields and the suggestion, and is the source of truth. Keep the two in sync.
(function () {
    var cfg = window.ccCalibration;
    var form = document.getElementById('cc-form');
    if (!cfg || !form) return;

    function num(el) {
        if (!el || el.value.trim() === '') return null;
        var v = Number(el.value.replace(',', '.'));
        return isFinite(v) ? v : null;
    }

    // "27" → 27, "3:05" → 185 (same as CalibrationsController.ParseSeconds).
    function seconds(text) {
        if (!text) return null;
        var parts = text.trim().replace('٫', ':').replace(',', ':').split(':');
        if (parts.length === 1) return /^\d+$/.test(parts[0]) ? Number(parts[0]) : null;
        if (parts.length === 2 && /^\d+$/.test(parts[0]) && /^\d+$/.test(parts[1]) && Number(parts[1]) < 60)
            return Number(parts[0]) * 60 + Number(parts[1]);
        return null;
    }

    function fmt(template, value) { return template.replace('{0}', value); }

    // Same format as CalibrationText.Ratio: "1:2.0", "1:2.13", "1:15", "1:15.9".
    function ratioText(r) {
        if (r >= 10) return '1:' + String(Math.round(r * 10) / 10);
        var two = (Math.round(r * 100) / 100).toFixed(2);
        return '1:' + (two.charAt(two.length - 1) === '0' ? two.slice(0, -1) : two);
    }

    function dayNumber(iso) {
        var p = iso.split('-');
        return Date.UTC(Number(p[0]), Number(p[1]) - 1, Number(p[2])) / 86400000;
    }

    var tdsInput = document.getElementById('cc-tds');

    function evaluateRow(row) {
        var r = cfg.recipes[Number(row.getAttribute('data-cc-row'))];
        var f = function (name) { return row.querySelector('[data-cc-field="' + name + '"]'); };
        var dose = num(f('dose')), yld = num(f('yield')), temp = num(f('temp')), time = seconds(f('time').value);
        var tds = num(tdsInput);
        var roast = f('roast').value;

        var failing = {};
        var doseOff = dose !== null && Math.abs(dose - r.dose) > r.doseTol;
        var yieldHigh = yld !== null && yld - r.yield > r.yieldTol;
        var yieldLow = yld !== null && r.yield - yld > r.yieldTol;
        var tempOff = temp !== null && Math.abs(temp - r.temp) > r.tempTol;
        var judgesTime = r.minTime !== null && r.maxTime !== null;
        var timeLow = judgesTime && time !== null && time < r.minTime;
        var timeHigh = judgesTime && time !== null && time > r.maxTime;
        var tdsOff = tds !== null && (tds < cfg.tdsMin || tds > cfg.tdsMax);
        if (doseOff) failing.dose = true;
        if (yieldHigh || yieldLow) failing.yield = true;
        if (doseOff || yieldHigh || yieldLow) failing.ratio = true;
        if (tempOff) failing.temp = true;
        if (timeLow || timeHigh) failing.time = true;

        // ratio + roast age (display)
        var ratioEl = row.querySelector('[data-cc-ratio]');
        ratioEl.textContent = dose && yld ? ratioText(yld / dose) : '—';
        ratioEl.classList.toggle('text-[rgb(var(--rgb-danger-text))]', !!failing.ratio);
        var ageEl = row.querySelector('[data-cc-age]');
        var roastWarn = null;
        if (roast) {
            var age = dayNumber(cfg.businessDate) - dayNumber(roast);
            ageEl.textContent = fmt(cfg.text.days, age);
            if (r.minRest !== null && r.maxRest !== null) {
                if (age < r.minRest) roastWarn = cfg.text.fresh;
                else if (age > r.maxRest) roastWarn = cfg.text.old;
            }
        } else {
            ageEl.textContent = '—';
        }

        ['dose', 'yield', 'temp', 'time'].forEach(function (name) { f(name).classList.toggle('cc-bad', !!failing[name]); });
        f('roast').classList.toggle('cc-warn', !!roastWarn);

        var complete = dose !== null && yld !== null && temp !== null && time !== null && tds !== null;
        var suggestFail = Object.keys(failing).length > 0 || tdsOff;
        var suggestEl = row.querySelector('[data-cc-suggest]');
        var suggestion = complete ? (suggestFail ? 'Fail' : 'Pass') : null;
        suggestEl.textContent = suggestion ? (suggestion === 'Pass' ? cfg.text.pass : cfg.text.fail) : '—';
        suggestEl.className = 'cc-pill ' + (suggestion === 'Pass' ? 'cc-tone-success' : suggestion === 'Fail' ? 'cc-tone-danger' : 'cc-tone-muted');

        var result = f('result');
        var auto = result.querySelector('[data-cc-auto]');
        auto.textContent = suggestion ? fmt(cfg.text.auto, suggestion === 'Pass' ? cfg.text.pass : cfg.text.fail) : auto.textContent.replace(/\s*\(.*\)$/, '');
        var overridden = result.value !== '' && suggestion !== null && result.value !== suggestion;
        var noteBox = row.querySelector('[data-cc-note-box]');
        var note = f('note');
        noteBox.classList.toggle('hidden', !overridden && note.value.trim() === '');
        note.required = overridden && !row.classList.contains('hidden');

        var fast = yieldHigh || timeLow, slow = yieldLow || timeHigh;
        var hintEl = row.querySelector('[data-cc-hint]');
        var hint = fast && !slow ? cfg.text.fast : slow && !fast ? cfg.text.slow : null;
        hintEl.textContent = hint ? '↳ ' + hint : '';
        hintEl.hidden = !hint;
        var roastEl = row.querySelector('[data-cc-roastwarn]');
        roastEl.textContent = roastWarn ? '↳ ' + roastWarn : '';
        roastEl.hidden = !roastWarn;
        row.querySelector('[data-cc-tdswarn]').hidden = !tdsOff;
    }

    function refresh() {
        var count = 0, waste = 0;
        form.querySelectorAll('[data-cc-row]').forEach(function (row) {
            var selected = !row.classList.contains('hidden');
            row.querySelectorAll('[data-cc-field]').forEach(function (el) {
                if (['roast', 'temp', 'grind', 'dose', 'time', 'yield', 'waste'].indexOf(el.getAttribute('data-cc-field')) >= 0)
                    el.required = selected;
            });
            if (!selected) return;
            count++;
            var w = num(row.querySelector('[data-cc-field="waste"]'));
            if (w) waste += w;
            evaluateRow(row);
        });
        document.getElementById('cc-waste-total').textContent = String(Math.round(waste * 10) / 10);
        document.getElementById('cc-save-text').textContent = fmt(cfg.text.save, count.toLocaleString(document.documentElement.lang === 'ar' ? 'ar-EG' : 'en-US'));
        document.getElementById('cc-empty').classList.toggle('hidden', count > 0);
    }

    form.querySelectorAll('[data-cc-toggle]').forEach(function (box) {
        box.addEventListener('change', function () {
            var row = form.querySelector('[data-cc-row="' + box.getAttribute('data-cc-toggle') + '"]');
            row.classList.toggle('hidden', !box.checked);
            var mark = box.parentElement.querySelector('.cc-chip-mark');
            if (mark) mark.textContent = box.checked ? '✓' : '+';
            refresh();
        });
    });
    form.addEventListener('input', refresh);
    form.addEventListener('change', refresh);
    refresh();
})();
