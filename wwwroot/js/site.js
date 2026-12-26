(function () {
    const root = document.documentElement;
    const reduceMotion = window.matchMedia('(prefers-reduced-motion: reduce)').matches;

    // ---- Tema claro / oscuro -------------------------------------------------
    const toggle = document.getElementById('darkModeToggle');
    const icon = document.getElementById('modeIcon');
    const syncTheme = () => {
        const dark = root.classList.contains('theme-dark');
        document.body.classList.toggle('dark-mode', dark); // lo usan otras partes (exportar PNG)
        if (toggle) toggle.checked = dark;
        if (icon) icon.className = dark ? 'fas fa-moon' : 'fas fa-sun';
    };
    const setTheme = (dark) => {
        const apply = () => {
            root.classList.toggle('theme-dark', dark);
            syncTheme();
            try { localStorage.setItem('darkMode', dark ? 'enabled' : 'disabled'); } catch (e) { }
            window.dispatchEvent(new CustomEvent('themechange', { detail: { dark } }));
        };
        if (document.startViewTransition && !reduceMotion) document.startViewTransition(apply); else apply();
    };
    syncTheme();
    if (toggle) toggle.addEventListener('change', () => setTheme(toggle.checked));

    // ---- Menú en pantallas chicas --------------------------------------------
    const openBtn = document.getElementById('railOpen');
    const scrim = document.getElementById('railScrim');
    const setRail = (open) => {
        document.body.classList.toggle('rail-open', open);
        if (openBtn) openBtn.setAttribute('aria-expanded', String(open));
    };
    if (openBtn) openBtn.addEventListener('click', () => setRail(!document.body.classList.contains('rail-open')));
    if (scrim) scrim.addEventListener('click', () => setRail(false));
    document.addEventListener('keydown', (e) => { if (e.key === 'Escape') setRail(false); });

    // ---- Dólar y bitcoin ------------------------------------------------------
    // window.Mercado.ready resuelve con { mep, dolares, btc, ... } (lo usa Mi portafolio para pasar a dólares)
    const ars0 = (v) => '$ ' + Number(v).toLocaleString('es-AR', { maximumFractionDigits: 0 });
    let mercadoResolve;
    window.Mercado = { data: null, ready: new Promise(r => { mercadoResolve = r; }) };
    const paintMercado = (d, prev) => {
        const box = document.getElementById('mkt');
        if (box) {
            box.hidden = false;
            box.querySelectorAll('.mkt-row[data-casa]').forEach(row => {
                const x = (d.dolares || []).find(z => z.casa === row.dataset.casa);
                const b = row.querySelector('b');
                if (!x || x.venta == null) { row.hidden = true; return; }
                row.hidden = false;
                b.textContent = ars0(x.venta);
                row.title = `${x.nombre}: compra ${x.compra != null ? ars0(x.compra) : '—'}, venta ${ars0(x.venta)}`;
                const old = prev && (prev.dolares || []).find(z => z.casa === x.casa);
                if (old && old.venta !== x.venta && !reduceMotion) {
                    b.classList.add(x.venta > old.venta ? 'flash-up' : 'flash-down');
                    setTimeout(() => b.classList.remove('flash-up', 'flash-down'), 900);
                }
            });
            const btc = box.querySelector('.btc');
            if (d.btc) {
                btc.hidden = false;
                btc.querySelector('b').textContent = 'US$ ' + Number(d.btc).toLocaleString('es-AR', { maximumFractionDigits: 0 });
                const sm = btc.querySelector('small');
                if (d.btcChange != null) {
                    sm.textContent = (d.btcChange >= 0 ? '+' : '') + Number(d.btcChange).toLocaleString('es-AR', { maximumFractionDigits: 1 }) + ' % en 24 h';
                    sm.className = d.btcChange >= 0 ? 'up' : 'down';
                } else sm.textContent = '';
            } else btc.hidden = true;
            const when = box.querySelector('.mkt-when');
            if (d.asOf) when.textContent = (d.stale ? 'Sin conexión: datos de las ' : 'Actualizado a las ') +
                new Date(d.asOf).toLocaleTimeString('es-AR', { hour: '2-digit', minute: '2-digit', hour12: false });
        }
        const tb = document.getElementById('tbMkt');
        if (tb) {
            tb.innerHTML = '';
            if (d.mep) tb.insertAdjacentHTML('beforeend', `<span>MEP <b>${ars0(d.mep)}</b></span>`);
            if (d.btc) tb.insertAdjacentHTML('beforeend', `<span>BTC <b>US$ ${Math.round(d.btc / 1000).toLocaleString('es-AR')} mil</b></span>`);
        }
    };
    const loadMercado = async (force) => {
        let prev = window.Mercado.data;
        if (!force) {
            try {
                const c = JSON.parse(sessionStorage.getItem('mercado') || 'null');
                if (c && Date.now() - c.t < 5 * 60 * 1000) { window.Mercado.data = c.d; paintMercado(c.d, null); mercadoResolve(c.d); return; }
            } catch (e) { }
        }
        try {
            const r = await fetch('/api/mercado', { headers: { Accept: 'application/json' } });
            if (!r.ok) throw new Error(r.status);
            const d = await r.json();
            window.Mercado.data = d;
            try { sessionStorage.setItem('mercado', JSON.stringify({ t: Date.now(), d })); } catch (e) { }
            paintMercado(d, prev);
            mercadoResolve(d);
            window.dispatchEvent(new CustomEvent('mercado', { detail: d }));
        } catch (e) { mercadoResolve(window.Mercado.data); }
    };
    if (document.getElementById('mkt')) {
        loadMercado(false);
        setInterval(() => { if (!document.hidden) loadMercado(true); }, 5 * 60 * 1000);
    }

    // ---- Números que cuentan hasta su valor ----------------------------------
    // <span data-count="1234.5" data-decimals="2" data-prefix="$ " data-suffix=" %">texto final</span>
    const fmt = (v, d) => v.toLocaleString('es-AR', { minimumFractionDigits: d, maximumFractionDigits: d });
    const countUp = (el) => {
        const target = parseFloat(el.dataset.count);
        if (!isFinite(target) || reduceMotion) return;
        const finalText = el.textContent;
        el.dataset.countFinal = finalText;
        const d = parseInt(el.dataset.decimals || '0', 10);
        const pre = el.dataset.prefix || '', suf = el.dataset.suffix || '';
        const dur = 900, t0 = performance.now();
        const step = (t) => {
            if (el.dataset.originalValue !== undefined) return; // el usuario ocultó los montos
            if (el.dataset.arsText !== undefined) return;       // se pasó a dólares mientras contaba
            const p = Math.min(1, (t - t0) / dur);
            const e = 1 - Math.pow(1 - p, 3);
            el.textContent = p < 1 ? pre + fmt(target * e, d) + suf : finalText;
            if (p < 1) requestAnimationFrame(step);
        };
        requestAnimationFrame(step);
    };
    document.querySelectorAll('[data-count]').forEach(countUp);

    // ---- Orden de tablas ------------------------------------------------------
    // Click (o Enter) en un encabezado ordena la tabla. Entiende números argentinos ($ 1.234,56 / 12,5 %)
    // y usa data-sort-value cuando la celda lo trae (por ejemplo, fechas).
    const sortValue = (td) => {
        if (!td) return null;
        const raw = (td.dataset.sortValue ?? td.dataset.originalValue ?? td.textContent).trim();
        if (raw === '' || raw === '–' || raw === '-' || raw === '***') return null;
        const t = raw.replace(/US\$|\$|%|\s|\+/g, '').replace('−', '-');
        if (/^-?\d{1,3}(\.\d{3})*(,\d+)?$/.test(t) || /^-?\d+(,\d+)?$/.test(t)) return parseFloat(t.replace(/\./g, '').replace(',', '.'));
        if (/^-?\d+(\.\d+)?$/.test(t)) return parseFloat(t);
        return raw.toLowerCase();
    };
    const sortable = (th) => th.textContent.trim() !== '' && !th.classList.contains('nosort') && th.textContent.trim() !== 'Detalle';
    const prepareTables = () => document.querySelectorAll('table.table:not([data-nosort])').forEach(table => {
        if (!table.tHead || table.dataset.sortReady) return;
        table.dataset.sortReady = '1';
        [...table.tHead.rows[0].cells].forEach(th => {
            if (!sortable(th)) return;
            th.tabIndex = 0;
            th.setAttribute('aria-sort', 'none');
            if (!th.title) th.title = 'Ordenar por ' + th.textContent.trim().toLowerCase();
        });
    });
    const sortBy = (th) => {
        const table = th.closest('table'), body = table.tBodies[0];
        if (!body || !sortable(th)) return;
        const idx = [...th.parentNode.cells].indexOf(th);
        const rows = [...body.rows];
        const vals = rows.map(r => sortValue(r.cells[idx]));
        const numeric = vals.some(v => typeof v === 'number');
        const prev = th.getAttribute('aria-sort');
        const dir = prev === 'none' || !prev ? (numeric ? 'descending' : 'ascending') : prev === 'ascending' ? 'descending' : 'ascending';
        const k = dir === 'ascending' ? 1 : -1;
        const order = rows.map((r, i) => i).sort((i, j) => {
            const a = vals[i], b = vals[j];
            if (a === null && b === null) return 0;
            if (a === null) return 1;          // vacíos siempre al final
            if (b === null) return -1;
            if (typeof a === 'number' && typeof b === 'number') return (a - b) * k;
            return String(a).localeCompare(String(b), 'es') * k;
        });
        order.forEach(i => body.appendChild(rows[i]));
        th.parentNode.querySelectorAll('th').forEach(x => { if (x.hasAttribute('aria-sort')) x.setAttribute('aria-sort', 'none'); delete x.dataset.sort; });
        th.setAttribute('aria-sort', dir);
        th.dataset.sort = dir === 'ascending' ? 'asc' : 'desc';
        if (!reduceMotion) rows.forEach(r => { r.classList.remove('sort-flash'); void r.offsetWidth; r.classList.add('sort-flash'); });
    };
    prepareTables();
    document.addEventListener('click', (e) => {
        const th = e.target.closest('table.table:not([data-nosort]) thead th');
        if (th) sortBy(th);
    });
    document.addEventListener('keydown', (e) => {
        const th = e.target.closest && e.target.closest('table.table thead th[tabindex]');
        if (th && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); sortBy(th); }
    });

    // ---- Barra de carga al navegar --------------------------------------------
    const startNav = () => document.body.classList.add('navigating');
    document.addEventListener('click', (e) => {
        const a = e.target.closest('a[href]');
        if (!a || e.defaultPrevented || e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
        if (a.target === '_blank' || a.hasAttribute('download')) return;
        const url = new URL(a.href, location.href);
        if (url.origin !== location.origin || url.hash && url.pathname === location.pathname || a.getAttribute('href').startsWith('javascript:')) return;
        startNav();
    });
    document.addEventListener('submit', (e) => { if (!e.defaultPrevented && !e.target.closest('[data-no-progress]')) startNav(); });
    window.addEventListener('pageshow', () => document.body.classList.remove('navigating'));

    // ---- Versión para imprimir (?print=1): abre el diálogo cuando terminaron los gráficos ----
    const params = new URLSearchParams(location.search);
    if (params.get('print') === '1') {
        window.addEventListener('load', () => setTimeout(() => window.print(), 1800));
        window.addEventListener('afterprint', () => {
            params.delete('print');
            location.replace(location.pathname + (params.toString() ? '?' + params : ''));
        });
    }

    // ---- Exportar el resumen como imagen -------------------------------------
    document.querySelectorAll('.generar-png').forEach((boton) => {
        boton.addEventListener('click', () => {
            const imagen = document.querySelector('#contenidoImagen');
            if (!imagen || typeof html2canvas === 'undefined') return;
            const nombreArchivo = imagen.getAttribute('data-nombre-img') || 'estadistica';
            let fondo = getComputedStyle(imagen).backgroundColor;
            if (fondo === 'rgba(0, 0, 0, 0)' || fondo === 'transparent') fondo = getComputedStyle(document.body).backgroundColor;
            html2canvas(imagen, { backgroundColor: fondo, scale: 2, useCORS: true }).then(canvas => {
                const link = document.createElement('a');
                link.download = `${nombreArchivo}.png`;
                link.href = canvas.toDataURL('image/png');
                link.click();
            });
        });
    });
})();

/** Lee un color del sistema visual (para gráficos). */
window.themeColor = function (name) {
    return getComputedStyle(document.documentElement).getPropertyValue(name).trim();
};
