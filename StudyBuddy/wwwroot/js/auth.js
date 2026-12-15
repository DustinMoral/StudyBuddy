
(function () {
    
    document.querySelectorAll('[data-toggle-password]').forEach(function (btn) {
        var input = document.getElementById(btn.dataset.togglePassword);
        if (!input) return;
        btn.addEventListener('click', function () {
            var show = input.type === 'password';
            input.type = show ? 'text' : 'password';
            btn.querySelector('i').className = 'bi ' + (show ? 'bi-eye-slash' : 'bi-eye');
            btn.setAttribute('aria-label', show ? 'Hide password' : 'Show password');
            btn.setAttribute('aria-pressed', show ? 'true' : 'false');
            input.focus();
        });
    });

    
    document.querySelectorAll('input[data-username]').forEach(function (i) {
        i.addEventListener('input', function () {
            var v = i.value.replace(/[^A-Za-z0-9_]/g, '');
            if (v !== i.value) i.value = v;
        });
    });

    
    var NAME_BAD = /[^\p{L}\p{M} .'’\-]/gu;
    document.querySelectorAll('input[data-name]').forEach(function (i) {
        var warn = document.getElementById(i.dataset.nameWarn);
        var timer = null;
        i.addEventListener('input', function () {
            var v = i.value.replace(NAME_BAD, '');
            if (v !== i.value) {
                i.value = v;
                if (warn) {
                    warn.classList.remove('d-none');
                    clearTimeout(timer);
                    timer = setTimeout(function () { warn.classList.add('d-none'); }, 3000);
                }
            }
        });
    });

    
    document.querySelectorAll('input[data-strength]').forEach(function (input) {
        var meter = document.getElementById(input.dataset.strength);
        if (!meter) return;
        var label = meter.querySelector('[data-label]');
        var hint = meter.querySelector('[data-hint]');

        function evaluate(pw) {
            var types = [/[a-z]/, /[A-Z]/, /\d/, /[^A-Za-z0-9]/].filter(function (r) { return r.test(pw); }).length;
            if (pw.length >= 10 && types === 4) return { level: 'excellent', text: 'Excellent', tip: 'Great password.' };
            if (pw.length >= 8 && types >= 3) {
                return {
                    level: 'strong', text: 'Strong',
                    tip: types === 4 ? 'Use 10 or more characters for Excellent.'
                        : 'Mix in all four types (lowercase, uppercase, number, symbol) and use 10+ characters for Excellent.'
                };
            }
            return { level: 'weak', text: 'Weak', tip: 'Use 8 to 12 characters and mix lowercase, uppercase, numbers and symbols.' };
        }

        function update() {
            var pw = input.value;
            if (!pw) { meter.classList.add('d-none'); meter.removeAttribute('data-level'); return; }
            var r = evaluate(pw);
            meter.classList.remove('d-none');
            meter.setAttribute('data-level', r.level);
            label.textContent = r.text;
            hint.textContent = r.tip;
        }
        input.addEventListener('input', update);
        update();
    });
})();