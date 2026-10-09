// 2026-10-02: behaviour for Views/Shared/_PasswordFields — show/hide, live rule checklist,
// confirm match and «توليد» (generate a password that satisfies the Identity rules rendered into
// data-pw-rules). The server re-validates everything; this is only feedback.
(function () {
    if (window.__pwFieldsInit) return;
    window.__pwFieldsInit = true;

    var UPPER = 'ABCDEFGHJKLMNPQRSTUVWXYZ';
    var LOWER = 'abcdefghijkmnpqrstuvwxyz';
    var DIGITS = '23456789';
    var SYMBOLS = '!@#$%*?';

    function test(kind, value, pw) {
        switch (kind) {
            case 'length': return pw.length >= value;
            case 'upper': return /[A-Z]/.test(pw);
            case 'lower': return /[a-z]/.test(pw);
            case 'digit': return /[0-9]/.test(pw);
            case 'symbol': return /[^a-zA-Z0-9]/.test(pw);
            case 'unique': return new Set(pw.split('')).size >= value;
            default: return true;
        }
    }

    function randomIndex(max) {
        var buf = new Uint32Array(1);
        window.crypto.getRandomValues(buf);
        return buf[0] % max;
    }

    function pick(set) { return set.charAt(randomIndex(set.length)); }

    function generate(rules) {
        var minLength = 12;
        rules.forEach(function (r) { if (r.kind === 'length' && r.value > minLength) minLength = r.value; });
        var all = UPPER + LOWER + DIGITS + SYMBOLS;
        for (var attempt = 0; attempt < 50; attempt++) {
            // One of each class, the rest random, then shuffled (Fisher–Yates).
            var chars = [pick(UPPER), pick(LOWER), pick(DIGITS), pick(SYMBOLS)];
            while (chars.length < minLength) chars.push(pick(all));
            for (var i = chars.length - 1; i > 0; i--) {
                var j = randomIndex(i + 1);
                var t = chars[i]; chars[i] = chars[j]; chars[j] = t;
            }
            var pw = chars.join('');
            if (rules.every(function (r) { return test(r.kind, r.value, pw); })) return pw;
        }
        return pw;
    }

    function init(group) {
        var rules = [];
        try { rules = JSON.parse(group.getAttribute('data-pw-rules') || '[]'); } catch (e) { }
        var input = group.querySelector('[data-pw-input]');
        var confirm = group.querySelector('[data-pw-confirm]');
        var mismatch = group.querySelector('[data-pw-mismatch]');
        var toggle = group.querySelector('[data-pw-toggle]');
        var gen = group.querySelector('[data-pw-generate]');

        function refresh() {
            var pw = input.value;
            group.querySelectorAll('[data-rule]').forEach(function (li) {
                var ok = test(li.getAttribute('data-rule'), parseInt(li.getAttribute('data-rule-value'), 10), pw);
                li.setAttribute('data-ok', ok ? 'true' : 'false');
            });
            if (confirm && mismatch)
                mismatch.hidden = !confirm.value || confirm.value === pw;
        }

        function setVisible(visible) {
            input.type = visible ? 'text' : 'password';
            if (confirm) confirm.type = input.type;
            toggle.querySelector('[data-pw-eye]').hidden = visible;
            toggle.querySelector('[data-pw-eye-off]').hidden = !visible;
        }

        input.addEventListener('input', refresh);
        if (confirm) confirm.addEventListener('input', refresh);
        toggle.addEventListener('click', function () { setVisible(input.type === 'password'); });
        if (gen) {
            gen.addEventListener('click', function () {
                input.value = generate(rules);
                if (confirm) confirm.value = input.value;
                setVisible(true);
                refresh();
                input.focus();
            });
        }
        refresh();
    }

    function initAll() { document.querySelectorAll('[data-pw-group]').forEach(init); }

    if (document.readyState === 'loading') document.addEventListener('DOMContentLoaded', initAll);
    else initAll();
})();
