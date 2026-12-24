(function () {
    document.addEventListener('DOMContentLoaded', () => {
        document.querySelectorAll('select[data-custom-target]').forEach((selectEl) => {
            const targetId = selectEl.dataset.customTarget;
            const wrap = targetId ? document.getElementById(targetId) : null;
            const input = wrap ? wrap.querySelector('input') : null;
            if (!wrap || !input) return;

            const sync = (shouldFocus) => {
                const isOther = selectEl.value === '__other__';
                wrap.classList.toggle('d-none', !isOther);
                input.required = isOther;
                if (isOther && shouldFocus) {
                    input.focus();
                } else if (!isOther) {
                    input.value = '';
                }
            };

            sync(false);
            selectEl.addEventListener('change', () => sync(true));
        });
    });
})();
