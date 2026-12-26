// Ranking fundamental por sector. Pide cada empresa al servidor (balances de la SEC, sin cupo),
// arma el top de cada sector a medida que llegan y guarda el resultado 24 h en el navegador.
(function () {
    const { num, pct, tone, signTone, esc, minibar } = An;
    const U = window.RK_UNIVERSE, SECTORS = window.RK_SECTORS;
    const KEY = 'rank:v1', TTL = 24 * 3600 * 1000, CONCURRENCY = 4;
    const $ = (id) => document.getElementById(id);
    const results = $('rkResults'), bar = $('rkBar'), text = $('rkText'), status = $('rkStatus');
    const reduce = window.matchMedia('(prefers-reduced-motion: reduce)').matches;

    const params = new URLSearchParams(location.search);
    const state = { sector: SECTORS.includes(params.get('sector')) ? params.get('sector') : '', top: 5, q: '' };
    let rows = {}, savedAt = null, running = false, seen = new Set();

    // ---- caché ----
    function load() {
        try {
            const c = JSON.parse(localStorage.getItem(KEY) || 'null');
            if (c && Date.now() - c.t < TTL) { rows = c.rows || {}; savedAt = c.t; }
        } catch (e) { }
    }
    function save() { try { localStorage.setItem(KEY, JSON.stringify({ t: savedAt = Date.now(), rows })); } catch (e) { } }

    // ---- cálculo ----
    async function run(force) {
        if (running) return;
        running = true;
        if (force) { rows = {}; seen = new Set(); }
        const todo = U.filter(u => !rows[u.symbol]);
        let done = U.length - todo.length;
        progress(done);
        let i = 0;
        async function worker() {
            while (i < todo.length) {
                const u = todo[i++];
                try {
                    const r = await fetch('/Ranking?handler=Score&symbol=' + encodeURIComponent(u.symbol));
                    if (r.status === 401) { location.href = '/Login?expired=1'; return; }
                    rows[u.symbol] = r.ok ? await r.json() : { ...u, error: `El servidor respondió ${r.status}.` };
                } catch (e) { rows[u.symbol] = { ...u, error: 'Sin conexión.' }; }
                done++;
                progress(done);
                render();
                if (done % 8 === 0) save();
            }
        }
        await Promise.all(Array.from({ length: CONCURRENCY }, worker));
        // Los errores transitorios no se guardan: se reintentan la próxima vez
        Object.keys(rows).forEach(k => { if (rows[k].error && /conexión|respondió|reintenta/i.test(rows[k].error)) delete rows[k]; });
        save();
        running = false;
        progress(U.length);
        render();
    }

    function progress(done) {
        const total = U.length;
        bar.style.width = (done / total * 100) + '%';
        status.classList.toggle('busy', done < total);
        if (done < total) text.textContent = `Analizando balances: ${done} de ${total} empresas`;
        else {
            const ok = Object.values(rows).filter(r => !r.error).length;
            const when = savedAt ? new Date(savedAt).toLocaleString('es-AR', { day: '2-digit', month: '2-digit', hour: '2-digit', minute: '2-digit', hour12: false }) : '';
            text.textContent = `${ok} empresas analizadas${when ? `, el ${when}` : ''}.`;
        }
    }

    // ---- armado ----
    const valid = (r) => r && !r.error && r.score != null && (r.confidence ?? 0) >= 60;
    function bySector(sector) {
        return U.filter(u => u.sector === sector).map(u => rows[u.symbol]).filter(valid).sort((a, b) => b.score - a.score);
    }
    function visible() {
        const q = state.q.trim().toLowerCase();
        const sectors = state.sector ? [state.sector] : SECTORS;
        return sectors.map(s => {
            let list = bySector(s);
            const ranked = list.map((r, k) => ({ ...r, rank: k + 1 }));
            let shown = q ? ranked.filter(r => r.symbol.toLowerCase().includes(q) || r.name.toLowerCase().includes(q))
                : state.sector ? ranked : ranked.slice(0, state.top);
            const missing = U.filter(u => u.sector === s && rows[u.symbol] && !valid(rows[u.symbol])).map(u => u.symbol);
            const pending = U.filter(u => u.sector === s && !rows[u.symbol]).length;
            return { sector: s, total: list.length, shown, missing, pending };
        }).filter(g => !q || g.shown.length);
    }

    const pill = (v) => v == null ? '<td class="num t-muted" data-v="">–</td>' : `<td class="num t-${tone(v)}" data-v="${v}">${v}</td>`;
    function row(r) {
        const isNew = !seen.has(r.symbol); seen.add(r.symbol);
        const v = r.valuation;
        const val = !v ? '<td class="num t-muted" data-v="">–</td>'
            : v.upside == null ? `<td class="num t-warn" data-v="">${esc(v.label)}</td>`
                : `<td class="num t-${signTone(v.upside)}" data-v="${v.upside}">${pct(v.upside, 0)}<div class="nm">${esc(v.label)}</div></td>`;
        return `<tr data-sym="${esc(r.symbol)}" class="${isNew && !reduce ? 'in' : ''}">
            <td class="rk-n" data-v="${r.rank}">${r.rank}</td>
            <td data-v="${esc(r.symbol)}"><span class="sym">${esc(r.symbol)}</span><div class="nm">${esc(r.name)}</div></td>
            <td data-v="${r.score}">${minibar(r.score)}<div class="nm">${esc(r.verdict)}</div></td>
            ${pill(r.calidad)}${pill(r.crecimiento)}${pill(r.salud)}
            <td class="num" data-v="${r.roe ?? ''}">${pct(r.roe, 0, false)}</td>
            <td class="num" data-v="${r.netMargin ?? ''}">${pct(r.netMargin, 0, false)}</td>
            <td class="num t-${signTone(r.revCagr)}" data-v="${r.revCagr ?? ''}">${pct(r.revCagr, 0)}</td>
            <td class="num" data-v="${r.netCash ? -1 : r.debtToEquity ?? ''}">${r.netCash ? 'caja neta' : num(r.debtToEquity, 2)}</td>
            ${val}
            <td class="rk-go">
                <a href="/FundamentalAnalysis?symbol=${encodeURIComponent(r.symbol)}" title="Análisis fundamental de ${esc(r.name)}" aria-label="Análisis fundamental de ${esc(r.name)}"><i class="fas fa-building-columns"></i></a>
                <a href="/TecnicalAnalysis?symbol=${encodeURIComponent(r.symbol)}" title="Análisis técnico de ${esc(r.name)}" aria-label="Análisis técnico de ${esc(r.name)}"><i class="fas fa-chart-line"></i></a>
            </td>
        </tr>`;
    }
    const HEAD = `<tr><th class="num">#</th><th>Empresa</th><th>Negocio</th><th class="num">Calidad</th><th class="num">Crecim.</th><th class="num">Salud</th>
        <th class="num">ROE</th><th class="num">Margen neto</th><th class="num">Ventas/año</th><th class="num">Deuda/patr.</th><th class="num">Precio</th><th></th></tr>`;

    function techLink(list, title) {
        return '/TecnicalAnalysis?symbols=' + encodeURIComponent(list.map(r => r.symbol).join(',')) + '&title=' + encodeURIComponent(title);
    }

    function render() {
        const groups = visible();
        results.innerHTML = groups.map(g => `
            <section class="an-card rk-sector">
                <div class="an-card-head">
                    <h2>${esc(g.sector)} <small>${g.total ? `${g.total} empresas con datos` : ''}${g.pending ? `, faltan ${g.pending}` : ''}</small></h2>
                    ${g.shown.length ? `<a class="an-btn ghost" href="${techLink(g.shown.slice(0, 10), 'Top ' + g.sector)}"><i class="fas fa-chart-line"></i> Momento técnico${state.sector || state.q ? '' : ` del top ${Math.min(state.top, g.shown.length)}`}</a>` : ''}
                </div>
                ${g.shown.length ? `<div class="an-table-wrap"><table class="an-table rk-table"><thead>${HEAD}</thead><tbody>${g.shown.map(row).join('')}</tbody></table></div>`
                    : `<div class="rk-wait">${g.pending ? 'Calculando…' : 'Sin empresas con datos suficientes.'}</div>`}
                ${g.missing.length && !state.q ? `<div class="an-foot">Sin datos suficientes: ${g.missing.map(esc).join(', ')}.</div>` : ''}
            </section>`).join('') || '<div class="empty"><strong>No hay coincidencias</strong>Probá con otro nombre o símbolo.</div>';

        // Botón global y tabla plana para exportar
        const all = groups.flatMap(g => g.shown.map(r => ({ ...r, sector: g.sector })));
        const tech = $('rkTech');
        tech.href = all.length ? techLink(all.slice(0, 40), state.sector ? 'Top ' + state.sector : 'Ranking por sector') : '#';
        tech.classList.toggle('disabled', !all.length);
        const flat = $('rkFlat');
        flat.tHead.innerHTML = `<tr><th>Sector</th><th>#</th><th>Símbolo</th><th>Empresa</th><th>Negocio</th><th>Calidad</th><th>Crecimiento</th><th>Salud</th><th>Accionista</th><th>ROE</th><th>Margen neto</th><th>Ventas/año</th><th>Deuda/patrimonio</th><th>Precio vs valor razonable</th></tr>`;
        flat.tBodies[0].innerHTML = all.map(r => `<tr><td>${esc(r.sector)}</td><td>${r.rank}</td><td>${esc(r.symbol)}</td><td>${esc(r.name)}</td>
            <td class="t-${tone(r.score)}">${r.score}</td><td>${r.calidad ?? '–'}</td><td>${r.crecimiento ?? '–'}</td><td>${r.salud ?? '–'}</td><td>${r.accionista ?? '–'}</td>
            <td>${pct(r.roe, 1, false)}</td><td>${pct(r.netMargin, 1, false)}</td><td>${pct(r.revCagr, 1)}</td><td>${r.netCash ? 'caja neta' : num(r.debtToEquity, 2)}</td>
            <td>${r.valuation ? (r.valuation.upside != null ? pct(r.valuation.upside, 0) + ' (' + esc(r.valuation.label) + ')' : esc(r.valuation.label)) : '–'}</td></tr>`).join('');
    }

    // ---- interacción ----
    results.addEventListener('click', (e) => {
        if (e.target.closest('a')) return;
        const tr = e.target.closest('tr[data-sym]');
        if (tr) location.href = '/FundamentalAnalysis?symbol=' + encodeURIComponent(tr.dataset.sym);
    });
    $('rkSectors').addEventListener('click', (e) => {
        const b = e.target.closest('button[data-sector]'); if (!b) return;
        state.sector = b.dataset.sector;
        syncControls();
        const u = new URL(location.href);
        state.sector ? u.searchParams.set('sector', state.sector) : u.searchParams.delete('sector');
        history.replaceState(null, '', u);
        render();
    });
    $('rkTop').addEventListener('click', (e) => {
        const b = e.target.closest('button[data-top]'); if (!b) return;
        state.top = parseInt(b.dataset.top, 10); syncControls(); render();
    });
    $('rkSearch').addEventListener('input', (e) => { state.q = e.target.value; render(); });
    $('rkRefresh').addEventListener('click', () => run(true));
    function syncControls() {
        document.querySelectorAll('#rkSectors button').forEach(b => b.setAttribute('aria-pressed', String(b.dataset.sector === state.sector)));
        document.querySelectorAll('#rkTop button').forEach(b => { b.setAttribute('aria-pressed', String(+b.dataset.top === state.top)); b.disabled = !!state.sector; });
    }
    Exporter.bind($('rkExport'), $('rkFlat'), { filename: 'Ranking_por_sector', sheet: 'Ranking', title: 'Ranking por sector', subtitle: 'Puntaje del negocio según balances de la SEC' });

    load();
    Object.values(rows).forEach(r => seen.add(r.symbol)); // lo guardado no se anima
    syncControls();
    render();
    run(false);
})();
