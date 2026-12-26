// Mi portafolio: ver en pesos o en dólares (MEP), y sugerencias del próximo aporte con el ranking por sector.
document.addEventListener('DOMContentLoaded', function () {
    const sel = document.getElementById('monedaSel');
    const note = document.querySelector('.usd-note');
    const els = () => document.querySelectorAll('[data-ars]');
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    let mep = sel && parseFloat(sel.dataset.mep) > 0 ? parseFloat(sel.dataset.mep) : null;
    let current = 'ARS';

    const fmtUsd = (v, dec, sign) => {
        const s = Math.abs(v).toLocaleString('es-AR', { minimumFractionDigits: dec, maximumFractionDigits: dec });
        return (v < 0 ? '-' : sign ? '+' : '') + 'US$ ' + s;
    };

    function apply(moneda, animate) {
        if (moneda === 'USD' && !mep) return;
        current = moneda;
        els().forEach(el => {
            if (el.dataset.arsText === undefined) el.dataset.arsText = el.dataset.originalValue ?? el.dataset.countFinal ?? el.textContent.trim();
            const v = parseFloat(el.dataset.ars);
            if (isNaN(v)) return;
            const dec = parseInt(el.dataset.dec || '0', 10);
            const text = moneda === 'USD' ? fmtUsd(v / mep, dec, el.dataset.sign === '1') : el.dataset.arsText;
            // Si los montos están ocultos (ojito), se cambia lo guardado y se deja el "***"
            if (el.dataset.originalValue !== undefined) el.dataset.originalValue = text;
            else el.textContent = text;
            if (animate && !reduce) { el.classList.remove('swap'); void el.offsetWidth; el.classList.add('swap'); }
        });
        if (sel) sel.querySelectorAll('button').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.moneda === moneda)));
        if (note) {
            note.hidden = moneda !== 'USD';
            note.textContent = `Convertido al dólar MEP de hoy ($ ${mep.toLocaleString('es-AR', { maximumFractionDigits: 2 })}). Los porcentajes siguen en pesos.`;
        }
        try { localStorage.setItem('moneda', moneda); } catch (e) { }
    }

    if (sel) {
        const usdBtn = sel.querySelector('[data-moneda="USD"]');
        const enable = () => { usdBtn.disabled = !mep; usdBtn.title = mep ? 'Ver en dólares, al dólar MEP' : 'No se pudo obtener el dólar MEP'; };
        enable();
        sel.addEventListener('click', (e) => {
            const b = e.target.closest('button[data-moneda]');
            if (b && !b.disabled && b.dataset.moneda !== current) apply(b.dataset.moneda, true);
        });
        // Si el servidor no tenía el MEP, lo toma de la franja del menú
        if (!mep && window.Mercado) window.Mercado.ready.then(d => { if (d && d.mep) { mep = d.mep; enable(); restore(); } });
        const restore = () => { let m = null; try { m = localStorage.getItem('moneda'); } catch (e) { } if (m === 'USD' && mep) apply('USD', false); };
        restore();
    }

    // ---- Próximo aporte: completa cada sector faltante con las mejores del ranking (si ya se calculó) ----
    const next = document.getElementById('dxNext');
    if (next) {
        let cache = null;
        try { cache = JSON.parse(localStorage.getItem('rank:v1') || 'null'); } catch (e) { }
        const owned = new Set(JSON.parse(next.dataset.owned || '[]').map(s => s.toUpperCase()));
        if (cache && cache.rows) {
            next.querySelectorAll('li[data-sector]').forEach(li => {
                const picks = Object.values(cache.rows)
                    .filter(r => r.sector === li.dataset.sector && r.score != null && !r.error && (r.confidence ?? 0) >= 60 && !owned.has(r.symbol))
                    .sort((a, b) => b.score - a.score).slice(0, 3);
                if (!picks.length) return;
                const box = li.querySelector('.dx-picks');
                box.innerHTML = picks.map(p => `<a class="pick" href="/FundamentalAnalysis?symbol=${encodeURIComponent(p.symbol)}" title="${p.name}: ${p.score}/100">${p.symbol} <small>${p.score}</small></a>`).join('') +
                    ` <small>del <a href="/Ranking?sector=${encodeURIComponent(li.dataset.sector)}">ranking</a></small>`;
            });
        }
    }
});
