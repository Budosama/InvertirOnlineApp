// LECAPs: simulador de monto y comisión, y curva de tasas.
(function () {
    const D = window.LT_DATA;
    const monto = document.getElementById('ltMonto'), com = document.getElementById('ltCom');
    const ars = (v) => '$ ' + Math.round(v).toLocaleString('es-AR');
    const pct = (v) => v.toLocaleString('es-AR', { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + ' %';

    function recalc() {
        const m = Math.max(0, parseFloat(monto.value) || 0);
        const c = Math.min(5, Math.max(0, parseFloat(String(com.value).replace(',', '.')) || 0)) / 100;
        document.querySelectorAll('.lt-cobras').forEach(el => {
            const alvto = parseFloat(el.dataset.alvto) / 100;
            const cobras = m * (1 - c) * (1 + alvto);
            el.textContent = m > 0 ? ars(cobras) : '—';
            el.title = m > 0 ? `Ganás ${ars(cobras - m)}` : '';
        });
        document.querySelectorAll('#ltTable tbody tr').forEach(tr => {
            const dias = parseInt(tr.dataset.dias, 10), alvto = parseFloat(tr.dataset.alvto) / 100;
            const neto = (1 - c) * (1 + alvto);
            const tea = (Math.pow(neto, 365 / dias) - 1) * 100;
            const cell = tr.querySelector('.lt-tean');
            cell.textContent = isFinite(tea) ? pct(tea) : '–';
            cell.classList.toggle('text-danger', tea < 0);
        });
    }
    [monto, com].forEach(i => i && i.addEventListener('input', recalc));
    recalc();

    // ---- Curva ----
    const canvas = document.getElementById('ltCurve');
    if (!canvas || typeof Chart === 'undefined') return;
    const css = (n) => getComputedStyle(document.documentElement).getPropertyValue(n).trim();
    let chart;
    function draw() {
        if (chart) chart.destroy();
        const maxX = Math.max(...D.points.map(p => p.x)) * 1.05, minX = Math.max(1, Math.min(...D.points.map(p => p.x)) * 0.8);
        const curve = [];
        for (let i = 0; i <= 40; i++) { const x = minX + (maxX - minX) * i / 40; curve.push({ x, y: D.curveA + D.curveB * Math.log(x) }); }
        const hline = (y) => [{ x: minX, y }, { x: maxX, y }];
        const ds = [
            { type: 'scatter', label: 'Letras', data: D.points, pointRadius: 5, pointHoverRadius: 7, backgroundColor: css('--c-accent'), borderColor: css('--c-surface'), borderWidth: 1.5, order: 1 },
            { type: 'line', label: 'Tendencia de la curva', pointStyle: 'line', data: curve, borderColor: css('--c-muted'), borderWidth: 1.5, pointRadius: 0, tension: 0, order: 3 },
        ];
        if (D.pfTea != null) ds.push({ type: 'line', label: 'Plazo fijo renovado', pointStyle: 'line', data: hline(D.pfTea), borderColor: css('--c-warn'), borderDash: [6, 5], borderWidth: 2, pointRadius: 0, order: 2 });
        if (D.infTea != null) ds.push({ type: 'line', label: 'Inflación esperada', pointStyle: 'line', data: hline(D.infTea), borderColor: css('--c-loss'), borderDash: [2, 4], borderWidth: 2, pointRadius: 0, order: 2 });
        chart = new Chart(canvas, {
            data: { datasets: ds },
            options: {
                responsive: true, maintainAspectRatio: false, animation: { duration: 700 },
                scales: {
                    x: { type: 'linear', min: 0, max: Math.ceil(maxX / 30) * 30, title: { display: true, text: 'Días al vencimiento', color: css('--c-muted') }, ticks: { color: css('--c-muted') }, grid: { color: css('--c-line') } },
                    y: { title: { display: true, text: 'Tasa efectiva anual (%)', color: css('--c-muted') }, ticks: { color: css('--c-muted'), callback: v => v + ' %' }, grid: { color: css('--c-line') } },
                },
                plugins: {
                    legend: { labels: { color: css('--c-muted'), usePointStyle: true, boxWidth: 8, font: { family: 'Archivo' } } },
                    tooltip: {
                        filter: (i) => i.datasetIndex === 0,
                        callbacks: { label: (c) => `${c.raw.t}: ${pct(c.raw.y)} anual, ${c.raw.x} días (${pct(c.raw.alvto)} al vencimiento)` },
                    },
                },
            },
            plugins: [{
                id: 'labels',
                afterDatasetsDraw(ch) {
                    const ctx = ch.ctx, meta = ch.getDatasetMeta(0);
                    ctx.save(); ctx.font = '600 11px Archivo, sans-serif'; ctx.fillStyle = css('--c-text'); ctx.textAlign = 'center';
                    meta.data.forEach((pt, i) => ctx.fillText(D.points[i].t, pt.x, pt.y - 10));
                    ctx.restore();
                },
            }],
        });
    }
    draw();
    window.addEventListener('themechange', () => setTimeout(draw, 50));
})();
