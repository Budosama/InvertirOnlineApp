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

    // ---- Números que cuentan hasta su valor ----------------------------------
    // <span data-count="1234.5" data-decimals="2" data-prefix="$ " data-suffix=" %">texto final</span>
    const fmt = (v, d) => v.toLocaleString('es-AR', { minimumFractionDigits: d, maximumFractionDigits: d });
    const countUp = (el) => {
        const target = parseFloat(el.dataset.count);
        if (!isFinite(target) || reduceMotion) return;
        const finalText = el.textContent;
        const d = parseInt(el.dataset.decimals || '0', 10);
        const pre = el.dataset.prefix || '', suf = el.dataset.suffix || '';
        const dur = 900, t0 = performance.now();
        const step = (t) => {
            if (el.dataset.originalValue !== undefined) return; // el usuario ocultó los montos
            const p = Math.min(1, (t - t0) / dur);
            const e = 1 - Math.pow(1 - p, 3);
            el.textContent = p < 1 ? pre + fmt(target * e, d) + suf : finalText;
            if (p < 1) requestAnimationFrame(step);
        };
        requestAnimationFrame(step);
    };
    document.querySelectorAll('[data-count]').forEach(countUp);

    // ---- Indicador de orden en tablas (el orden lo hace tablas.js) ----------
    document.addEventListener('click', (e) => {
        const th = e.target.closest('.table thead th');
        if (!th) return;
        const next = th.dataset.sort === 'asc' ? 'desc' : 'asc';
        th.closest('tr').querySelectorAll('th').forEach(x => delete x.dataset.sort);
        th.dataset.sort = next;
        if (!reduceMotion) {
            const body = th.closest('table').tBodies[0];
            if (body) setTimeout(() => [...body.rows].forEach(r => {
                r.classList.remove('sort-flash'); void r.offsetWidth; r.classList.add('sort-flash');
            }), 0);
        }
    });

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
