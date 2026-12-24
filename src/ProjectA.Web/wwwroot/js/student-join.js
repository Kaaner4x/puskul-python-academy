(function () {
    const NAME_REGEX = /^[a-zA-Z0-9çğıöşüÇĞİÖŞÜ _.\-]{3,20}$/;
    const LABEL_REGEX = /^[a-zA-Z0-9çğıöşüÇĞİÖŞÜ _.\-+/]{2,40}$/;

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
                    input.setCustomValidity('');
                }
            };

            sync(false);
            selectEl.addEventListener('change', () => sync(true));
        });

        const form = document.querySelector('form[action="/Katil"]');
        const nameInput = document.getElementById('studentNameInput');
        const gradeInput = document.getElementById('gradeInput');
        const fieldInput = document.getElementById('fieldInput');
        const customGradeInput = document.getElementById('customGradeInput');
        const customFieldInput = document.getElementById('customFieldInput');

        const validateName = () => {
            if (!nameInput) return;
            const trimmed = nameInput.value.trim();
            if (!trimmed) {
                nameInput.setCustomValidity('');
                return;
            }
            if (trimmed.length < 3 || trimmed.length > 20) {
                nameInput.setCustomValidity('Ad soyad 3 ile 20 karakter arasında olmalıdır.');
            } else if (!NAME_REGEX.test(trimmed)) {
                nameInput.setCustomValidity('Ad soyad yalnızca harf, rakam, boşluk, _, - veya . içerebilir.');
            } else {
                nameInput.setCustomValidity('');
            }
        };

        const validateCustomInput = (input, label) => {
            if (!input || !input.required) {
                if (input) input.setCustomValidity('');
                return;
            }
            const trimmed = input.value.trim();
            if (trimmed.length < 2 || trimmed.length > 40) {
                input.setCustomValidity(`${label} 2 ile 40 karakter arasında olmalıdır.`);
            } else if (!LABEL_REGEX.test(trimmed)) {
                input.setCustomValidity(`${label} geçersiz karakter içeriyor.`);
            } else {
                input.setCustomValidity('');
            }
        };

        if (nameInput) nameInput.addEventListener('input', validateName);
        if (customGradeInput) customGradeInput.addEventListener('input', () => validateCustomInput(customGradeInput, 'Sınıf adı'));
        if (customFieldInput) customFieldInput.addEventListener('input', () => validateCustomInput(customFieldInput, 'Alan adı'));
        if (gradeInput) gradeInput.addEventListener('change', () => gradeInput.setCustomValidity(''));
        if (fieldInput) fieldInput.addEventListener('change', () => fieldInput.setCustomValidity(''));

        if (form) {
            form.addEventListener('submit', () => {
                if (nameInput) nameInput.value = nameInput.value.trim();
                if (customGradeInput) customGradeInput.value = customGradeInput.value.trim();
                if (customFieldInput) customFieldInput.value = customFieldInput.value.trim();
                validateName();
                validateCustomInput(customGradeInput, 'Sınıf adı');
                validateCustomInput(customFieldInput, 'Alan adı');
                if (gradeInput && !gradeInput.value) gradeInput.setCustomValidity('Lütfen sınıfını seç.');
                if (fieldInput && !fieldInput.value) fieldInput.setCustomValidity('Lütfen alanını seç.');
            });
        }
    });
})();
