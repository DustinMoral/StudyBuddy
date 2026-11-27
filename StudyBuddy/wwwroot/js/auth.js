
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
})();