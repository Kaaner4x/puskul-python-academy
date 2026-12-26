/**
 * Püskül Akademi - CSP-Safe Offline SVG Analytics Charts for Admin Dashboard
 * Renders crisp Flat Redshift grouped bar charts, progress bars, and histograms
 * from JSON payload (#adminAnalyticsData) with zero inline JS or external CDNs.
 */
(function () {
    const SVG_NS = 'http://www.w3.org/2000/svg';
    const COLORS = {
        v1: '#6A3A9A',
        v1Soft: '#ECE4F6',
        v2: '#0284C7',
        v2Soft: '#E0F2FE',
        success: '#0F9D76',
        warning: '#C25E00',
        danger: '#D91E5B',
        ink: '#241A32',
        muted: '#6A5A7A',
        grid: '#E4DFEE',
        barBg: '#F4F2F8'
    };

    function svgEl(tag, attrs = {}, text = null) {
        const el = document.createElementNS(SVG_NS, tag);
        for (const [k, v] of Object.entries(attrs)) {
            el.setAttribute(k, String(v));
        }
        if (text !== null) el.textContent = String(text);
        return el;
    }

    function htmlEl(tag, className, text = null) {
        const el = document.createElement(tag);
        if (className) el.className = className;
        if (text !== null) el.textContent = String(text);
        return el;
    }

    function clampPct(val) {
        const n = Number(val) || 0;
        return Math.max(0, Math.min(100, n));
    }

    function renderDonut(container, percent, color) {
        if (!container) return;
        container.textContent = '';
        const pct = clampPct(percent);
        const r = 24;
        const c = 2 * Math.PI * r;
        const dash = (pct / 100) * c;

        const svg = svgEl('svg', { viewBox: '0 0 64 64', class: 'admin-donut-svg', role: 'img', 'aria-label': `%${pct}` });
        svg.appendChild(svgEl('circle', { cx: 32, cy: 32, r, fill: 'none', stroke: COLORS.grid, 'stroke-width': 7 }));
        svg.appendChild(svgEl('circle', {
            cx: 32, cy: 32, r, fill: 'none', stroke: color, 'stroke-width': 7,
            'stroke-linecap': 'round',
            'stroke-dasharray': `${dash.toFixed(1)} ${c.toFixed(1)}`,
            transform: 'rotate(-90 32 32)'
        }));
        svg.appendChild(svgEl('text', {
            x: 32, y: 36, 'text-anchor': 'middle', fill: COLORS.ink,
            'font-size': 12, 'font-weight': 800
        }, `%${Math.round(pct)}`));
        container.appendChild(svg);
    }

    /**
     * Grouped vertical bar chart comparing two series (e.g., V1 vs V2 across tasks or metrics)
     */
    function renderGroupedBarChart(container, items, options) {
        if (!container) return;
        container.textContent = '';
        if (!Array.isArray(items) || items.length === 0) {
            container.appendChild(htmlEl('div', 'text-muted small text-center py-4', 'Henüz karşılaştırılacak veri yok.'));
            return;
        }

        const maxVal = options.maxVal || Math.max(10, ...items.flatMap((it) => [Number(it.a) || 0, Number(it.b) || 0]));
        const suffix = options.suffix || '';
        const labelA = options.labelA || 'V1';
        const labelB = options.labelB || 'V2';
        const colorA = options.colorA || COLORS.v1;
        const colorB = options.colorB || COLORS.v2;

        const w = 560;
        const h = 220;
        const padL = 38;
        const padR = 14;
        const padT = 22;
        const padB = 38;
        const plotW = w - padL - padR;
        const plotH = h - padT - padB;

        const svg = svgEl('svg', { viewBox: `0 0 ${w} ${h}`, class: 'admin-chart-svg', role: 'img', 'aria-label': options.ariaLabel || 'Karşılaştırma grafiği' });

        // Horizontal gridlines (0%, 25%, 50%, 75%, 100% of maxVal)
        for (let step = 0; step <= 4; step++) {
            const frac = step / 4;
            const y = padT + plotH - frac * plotH;
            const tickVal = Math.round(maxVal * frac);
            svg.appendChild(svgEl('line', { x1: padL, y1: y, x2: w - padR, y2: y, stroke: COLORS.grid, 'stroke-width': 1 }));
            svg.appendChild(svgEl('text', {
                x: padL - 6, y: y + 3.5, 'text-anchor': 'end', fill: COLORS.muted,
                'font-size': 10, 'font-weight': 700
            }, `${tickVal}${suffix === '%' ? '%' : ''}`));
        }

        const slotW = plotW / items.length;
        const barW = Math.min(24, Math.max(10, (slotW - 18) / 2));
        const gap = 4;

        items.forEach((item, idx) => {
            const cx = padL + slotW * idx + slotW / 2;
            const valA = Math.max(0, Number(item.a) || 0);
            const valB = Math.max(0, Number(item.b) || 0);
            const hA = (valA / maxVal) * plotH;
            const hB = (valB / maxVal) * plotH;
            const xA = cx - barW - gap / 2;
            const xB = cx + gap / 2;
            const yA = padT + plotH - hA;
            const yB = padT + plotH - hB;

            const rectA = svgEl('rect', { x: xA, y: yA, width: barW, height: Math.max(2, hA), rx: 3, fill: colorA });
            rectA.appendChild(svgEl('title', {}, `${item.label} • ${labelA}: ${valA}${suffix}`));
            svg.appendChild(rectA);

            const rectB = svgEl('rect', { x: xB, y: yB, width: barW, height: Math.max(2, hB), rx: 3, fill: colorB });
            rectB.appendChild(svgEl('title', {}, `${item.label} • ${labelB}: ${valB}${suffix}`));
            svg.appendChild(rectB);

            svg.appendChild(svgEl('text', {
                x: xA + barW / 2, y: Math.max(12, yA - 4), 'text-anchor': 'middle', fill: colorA,
                'font-size': 9.5, 'font-weight': 800
            }, `${Math.round(valA)}`));

            svg.appendChild(svgEl('text', {
                x: xB + barW / 2, y: Math.max(12, yB - 4), 'text-anchor': 'middle', fill: colorB,
                'font-size': 9.5, 'font-weight': 800
            }, `${Math.round(valB)}`));

            svg.appendChild(svgEl('text', {
                x: cx, y: h - 14, 'text-anchor': 'middle', fill: COLORS.ink,
                'font-size': 10.5, 'font-weight': 700
            }, item.label));
        });

        container.appendChild(svg);

        // Clean legend
        const legend = htmlEl('div', 'admin-chart-legend');
        const legA = htmlEl('span', 'admin-legend-item');
        const dotA = htmlEl('span', 'admin-legend-dot');
        dotA.style.backgroundColor = colorA;
        legA.appendChild(dotA);
        legA.appendChild(document.createTextNode(labelA));

        const legB = htmlEl('span', 'admin-legend-item');
        const dotB = htmlEl('span', 'admin-legend-dot');
        dotB.style.backgroundColor = colorB;
        legB.appendChild(dotB);
        legB.appendChild(document.createTextNode(labelB));

        legend.appendChild(legA);
        legend.appendChild(legB);
        container.appendChild(legend);
    }

    /**
     * Horizontal comparative bar list (Grades, Fields, or Task Difficulty)
     */
    function renderHorizontalBars(container, rows, options) {
        if (!container) return;
        container.textContent = '';
        if (!Array.isArray(rows) || rows.length === 0) {
            container.appendChild(htmlEl('div', 'text-muted small text-center py-4', 'Henüz veri yok.'));
            return;
        }

        const list = htmlEl('div', 'admin-hbar-list');
        const maxVal = options.maxVal || Math.max(1, ...rows.map((r) => Number(r.value) || 0));

        rows.forEach((row) => {
            const val = Number(row.value) || 0;
            const pct = Math.max(0, Math.min(100, (val / maxVal) * 100));

            const item = htmlEl('div', 'admin-hbar-item');
            const top = htmlEl('div', 'admin-hbar-head');
            const left = htmlEl('span', 'fw-bold small text-dark', row.label);
            if (row.badge) {
                const b = htmlEl('span', 'badge bg-light text-muted border ms-1', row.badge);
                left.appendChild(b);
            }
            const right = htmlEl('span', 'small fw-bold', row.valueLabel || `${val}`);
            top.appendChild(left);
            top.appendChild(right);

            const track = htmlEl('div', 'admin-hbar-track');
            const fill = htmlEl('div', 'admin-hbar-fill');
            fill.style.width = `${pct.toFixed(1)}%`;
            fill.style.backgroundColor = row.color || options.color || COLORS.v1;
            track.appendChild(fill);

            item.appendChild(top);
            item.appendChild(track);

            if (row.sub) {
                item.appendChild(htmlEl('div', 'stat-micro-note text-muted mt-1', row.sub));
            }
            list.appendChild(item);
        });

        container.appendChild(list);
    }

    function initAdminCharts() {
        const dataNode = document.getElementById('adminAnalyticsData');
        if (!dataNode) return;

        let data;
        try {
            data = JSON.parse(dataNode.textContent || '{}');
        } catch {
            return;
        }

        // 1. Overall Donut
        renderDonut(document.getElementById('overallSuccessDonut'), data.overall?.avgProgressPercent || 0, COLORS.v1);

        // 2. V1 vs V2 Core Metrics Chart (Success, Learning G1-4, Evaluation G5-6)
        renderGroupedBarChart(
            document.getElementById('chartVersionMetrics'),
            [
                { label: 'Genel Başarı', a: data.v1?.avgProgressPercent || 0, b: data.v2?.avgProgressPercent || 0 },
                { label: 'Medyan', a: data.v1?.medianProgressPercent || 0, b: data.v2?.medianProgressPercent || 0 },
                { label: 'Öğrenme (G1–4)', a: data.v1?.avgLearningProgressPercent || 0, b: data.v2?.avgLearningProgressPercent || 0 },
                { label: 'Değerlendirme (G5–6)', a: data.v1?.avgTransferProgressPercent || 0, b: data.v2?.avgTransferProgressPercent || 0 }
            ],
            {
                maxVal: 100,
                suffix: '%',
                labelA: `V1 Parçalı (${data.v1?.studentCount || 0} öğr.)`,
                labelB: `V2 Tek Video (${data.v2?.studentCount || 0} öğr.)`,
                colorA: COLORS.v1,
                colorB: COLORS.v2,
                ariaLabel: 'Versiyon 1 ve Versiyon 2 başarı karşılaştırma grafiği'
            }
        );

        // 3. Per-Task V1 vs V2 Completion Rate Chart
        const tasks = Array.isArray(data.tasks) ? data.tasks : [];
        renderGroupedBarChart(
            document.getElementById('chartTaskVersionSuccess'),
            tasks.map((t) => ({
                label: `G${t.taskId}`,
                a: t.v1CompletionRatePercent || 0,
                b: t.v2CompletionRatePercent || 0
            })),
            {
                maxVal: 100,
                suffix: '%',
                labelA: 'V1 Tamamlama %',
                labelB: 'V2 Tamamlama %',
                colorA: COLORS.v1,
                colorB: COLORS.v2,
                ariaLabel: 'Görev bazlı V1 ve V2 tamamlama oranları'
            }
        );

        // 4. Per-Task V1 vs V2 Avg Time (seconds)
        renderGroupedBarChart(
            document.getElementById('chartTaskVersionTime'),
            tasks.map((t) => ({
                label: `G${t.taskId}`,
                a: t.v1AvgTimeSeconds || 0,
                b: t.v2AvgTimeSeconds || 0
            })),
            {
                suffix: ' sn',
                labelA: 'V1 Ort. Süre (sn)',
                labelB: 'V2 Ort. Süre (sn)',
                colorA: COLORS.success,
                colorB: COLORS.warning,
                ariaLabel: 'Görev bazlı V1 ve V2 ortalama çözüm süreleri'
            }
        );

        // 5. Grade Comparison Horizontal Bars
        const grades = (Array.isArray(data.grades) ? data.grades : []).filter((g) => g.studentCount > 0 || ['5. Sınıf', '6. Sınıf', '7. Sınıf', '8. Sınıf'].includes(g.groupName));
        renderHorizontalBars(
            document.getElementById('chartGradeComparison'),
            grades.map((g) => ({
                label: g.groupName,
                badge: `${g.studentCount} öğr.`,
                value: g.avgProgressPercent,
                valueLabel: `%${g.avgProgressPercent}`,
                sub: `G1–4: %${g.avgLearningProgressPercent} • G5–6: %${g.avgTransferProgressPercent} • Ort. Hata: ${g.avgErrors} • Süre: ${g.avgTimeSeconds} sn`,
                color: COLORS.v1
            })),
            { maxVal: 100 }
        );

        // 6. Field Comparison Horizontal Bars
        const fields = (Array.isArray(data.fields) ? data.fields : []).filter((f) => f.studentCount > 0);
        renderHorizontalBars(
            document.getElementById('chartFieldComparison'),
            fields.map((f) => ({
                label: f.groupName,
                badge: `${f.studentCount} öğr.`,
                value: f.avgProgressPercent,
                valueLabel: `%${f.avgProgressPercent}`,
                sub: `G1–4: %${f.avgLearningProgressPercent} • G5–6: %${f.avgTransferProgressPercent} • Hata: ${f.avgErrors} • Video: ${f.avgVideoWatchSeconds} sn`,
                color: COLORS.v2
            })),
            { maxVal: 100 }
        );

        // 7. Score Distribution Histogram (V1 vs V2 across 4 score bands)
        const students = Array.isArray(data.students) ? data.students : [];
        const bands = [
            { label: '%0–25', min: 0, max: 25, a: 0, b: 0 },
            { label: '%26–50', min: 25.01, max: 50, a: 0, b: 0 },
            { label: '%51–75', min: 50.01, max: 75, a: 0, b: 0 },
            { label: '%76–100', min: 75.01, max: 100, a: 0, b: 0 }
        ];
        students.forEach((s) => {
            const p = Number(s.progressPercent) || 0;
            const band = bands.find((b) => p >= b.min && p <= b.max) || bands[0];
            if ((s.experimentVersion || 'V1').toUpperCase() === 'V2') band.b++;
            else band.a++;
        });
        renderGroupedBarChart(
            document.getElementById('chartScoreDistribution'),
            bands,
            {
                suffix: ' öğr.',
                labelA: 'V1 Öğrenci Sayısı',
                labelB: 'V2 Öğrenci Sayısı',
                colorA: COLORS.v1,
                colorB: COLORS.v2,
                ariaLabel: 'V1 ve V2 başarı dağılımı histogramı'
            }
        );

        // 8. Task Error & Difficulty Ranking
        renderHorizontalBars(
            document.getElementById('chartTaskDifficulty'),
            tasks.map((t) => ({
                label: `Görev ${t.taskId}`,
                badge: `%${t.completionRatePercent} tamamladı`,
                value: t.avgErrors,
                valueLabel: `${t.avgErrors} hata`,
                sub: `Ort. Deneme: ${t.avgAttempts} • V1 Hata: ${t.v1AvgErrors} / V2 Hata: ${t.v2AvgErrors} • Ort. Süre: ${t.avgTimeSeconds} sn`,
                color: t.avgErrors >= 2 ? COLORS.danger : (t.avgErrors >= 1 ? COLORS.warning : COLORS.success)
            })),
            { maxVal: Math.max(2, ...tasks.map((t) => Number(t.avgErrors) || 0)) }
        );
    }

    if (document.readyState === 'loading') {
        document.addEventListener('DOMContentLoaded', initAdminCharts);
    } else {
        initAdminCharts();
    }
})();
