/**
 * RhythmCode (Püskül) - CSP-Safe Teacher Panel UI Actions (No Inline JS)
 * Handles declarative confirm prompts (data-confirm-message), print buttons (data-print-trigger),
 * and back navigation (data-back-trigger).
 */
(function () {
    document.addEventListener('DOMContentLoaded', () => {
        document.querySelectorAll('form[data-confirm-message]').forEach((form) => {
            form.addEventListener('submit', (e) => {
                const msg = form.getAttribute('data-confirm-message') || 'Bu işlemi onaylıyor musunuz?';
                if (!window.confirm(msg)) {
                    e.preventDefault();
                }
            });
        });

        document.querySelectorAll('[data-print-trigger]').forEach((btn) => {
            btn.addEventListener('click', () => window.print());
        });

        document.querySelectorAll('[data-back-trigger]').forEach((btn) => {
            btn.addEventListener('click', (e) => {
                e.preventDefault();
                if (window.history.length > 1) {
                    window.history.back();
                } else {
                    window.location.href = '/Admin/Panel';
                }
            });
        });

        const searchInput = document.getElementById('studentSearchInput');
        const gradeFilter = document.getElementById('studentGradeFilter');
        const fieldFilter = document.getElementById('studentFieldFilter');
        const visibleCountEl = document.getElementById('studentVisibleCount');
        const studentRows = Array.from(document.querySelectorAll('tr[data-student-row]'));

        if (studentRows.length > 0 && (searchInput || gradeFilter || fieldFilter)) {
            const applyFilters = () => {
                const q = (searchInput ? searchInput.value : '').trim().toLocaleLowerCase('tr-TR');
                const g = gradeFilter ? gradeFilter.value : '';
                const f = fieldFilter ? fieldFilter.value : '';
                let visible = 0;

                studentRows.forEach((row) => {
                    const name = row.getAttribute('data-student-name') || '';
                    const grade = row.getAttribute('data-student-grade') || '';
                    const field = row.getAttribute('data-student-field') || '';
                    const matches = (!q || name.includes(q)) && (!g || grade === g) && (!f || field === f);
                    row.classList.toggle('d-none', !matches);
                    if (matches) visible++;
                });

                if (visibleCountEl) {
                    visibleCountEl.textContent = String(visible);
                }
            };

            if (searchInput) searchInput.addEventListener('input', applyFilters);
            if (gradeFilter) gradeFilter.addEventListener('change', applyFilters);
            if (fieldFilter) fieldFilter.addEventListener('change', applyFilters);
        }

        document.querySelectorAll('input[data-table-search]').forEach((input) => {
            const group = input.getAttribute('data-table-search');
            if (!group) return;
            const rows = Array.from(document.querySelectorAll(`tr[data-table-group="${group}"]`));
            if (rows.length === 0) return;

            const versionSelect = document.querySelector(`select[data-table-version="${group}"]`);
            const gradeSelect = document.querySelector(`select[data-table-grade="${group}"]`);

            const applyGroupFilter = () => {
                const q = input.value.trim().toLocaleLowerCase('tr-TR');
                const ver = versionSelect ? versionSelect.value : '';
                const gr = gradeSelect ? gradeSelect.value : '';

                rows.forEach((row) => {
                    const haystack = (row.getAttribute('data-search-text') || '').toLocaleLowerCase('tr-TR');
                    const rowVer = row.getAttribute('data-student-version') || '';
                    const rowGrade = row.getAttribute('data-student-grade') || '';
                    const matchQ = !q || haystack.includes(q);
                    const matchV = !ver || rowVer === ver;
                    const matchG = !gr || rowGrade === gr;
                    row.classList.toggle('d-none', !(matchQ && matchV && matchG));
                });
            };

            input.addEventListener('input', applyGroupFilter);
            if (versionSelect) versionSelect.addEventListener('change', applyGroupFilter);
            if (gradeSelect) gradeSelect.addEventListener('change', applyGroupFilter);
        });
        if (typeof window !== 'undefined' && window.bootstrap && typeof window.bootstrap.Tooltip === 'function') {
            document.querySelectorAll('[data-bs-toggle="tooltip"]').forEach((el) => {
                new window.bootstrap.Tooltip(el, { trigger: 'hover focus click' });
            });
        }
    });
})();
