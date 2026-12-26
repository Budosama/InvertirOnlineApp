/** Color del sistema visual (variables CSS del sitio). */
function tc(name) { return getComputedStyle(document.documentElement).getPropertyValue(name).trim(); }
/** Mismo color con transparencia (acepta #rrggbb). */
function alpha(hex, a) {
    const m = /^#?([0-9a-f]{6})$/i.exec(hex || ''); if (!m) return hex;
    const n = parseInt(m[1], 16); return `rgba(${n >> 16},${(n >> 8) & 255},${n & 255},${a})`;
}
// Utilidades compartidas de Análisis técnico y fundamental.
window.An = (function () {
    const nf = (d) => new Intl.NumberFormat('es-AR', { minimumFractionDigits: d, maximumFractionDigits: d });

    function num(v, d = 2) { return v === null || v === undefined || isNaN(v) ? '–' : nf(d).format(v); }
    function pct(v, d = 1, signed = true) {
        if (v === null || v === undefined || isNaN(v)) return '–';
        return (signed && v > 0 ? '+' : '') + nf(d).format(v) + '%';
    }
    function tone(score) {
        if (score === null || score === undefined) return 'muted';
        return score >= 70 ? 'good' : score >= 55 ? 'ok' : score >= 45 ? 'neutral' : score >= 35 ? 'warn' : 'bad';
    }
    function signTone(v) { return v === null || v === undefined ? 'muted' : v > 0 ? 'good' : v < 0 ? 'bad' : 'neutral'; }
    function esc(s) { return String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c])); }
    function minibar(score) {
        if (score === null || score === undefined) return '<span class="t-muted">–</span>';
        return `<span class="an-minibar" style="--c:var(--${tone(score)})"><i style="width:${score}%"></i></span><b class="t-${tone(score)}">${score}</b>`;
    }

    /**
     * Pide las filas de a una (el servidor respeta el límite por minuto de la API)
     * y las va agregando a la tabla, mostrando el progreso.
     */
    // ---- Memoria de la última consulta (sessionStorage: vive mientras la pestaña esté abierta) ----
    const store = {
        get(k) { try { return JSON.parse(sessionStorage.getItem(k)); } catch { return null; } },
        set(k, v) { try { sessionStorage.setItem(k, JSON.stringify(v)); } catch { /* sin espacio o bloqueado: se ignora */ } },
    };
    const MAX_AGE_MS = 6 * 60 * 60 * 1000;
    const hhmm = (ts) => new Date(ts).toLocaleTimeString('es-AR', { hour: '2-digit', minute: '2-digit', hour12: false });

    /** Recuerda la URL del listado actual para el botón "Volver al listado" de la ficha. */
    function rememberList(page) {
        const u = new URL(location.href);
        u.searchParams.delete('refresh');
        store.set('an:list:' + page, u.pathname + u.search);
    }

    /** Apunta el botón "Volver al listado" al último listado visto (o al portafolio). */
    function backLink(el, page) {
        const saved = store.get('an:list:' + page);
        if (el && saved) el.href = saved;
    }

    async function loadRows({ symbols, url, tbody, progress, render, onEach, cacheKey }) {
        const key = cacheKey ? 'an:rows:' + cacheKey : null;
        const refresh = new URL(location.href).searchParams.has('refresh');
        const saved = key && !refresh ? store.get(key) : null;
        const refreshUrl = (() => { const u = new URL(location.href); u.searchParams.set('refresh', '1'); return u.pathname + u.search; })();

        // Si ya se consultó hace poco, se muestra lo guardado sin volver a pedir nada.
        if (saved && Date.now() - saved.ts < MAX_AGE_MS && symbols.every(s => saved.rows[s])) {
            symbols.forEach(s => {
                const tr = document.createElement('tr');
                tr.dataset.symbol = s;
                tr.innerHTML = saved.rows[s];
                tbody.appendChild(tr);
            });
            progress.innerHTML = `Mostrando la última consulta, de las ${hhmm(saved.ts)}. <a href="${refreshUrl}">Actualizar</a>`;
            return;
        }
        const cache = { ts: Date.now(), rows: {} };
        const rows = {};
        symbols.forEach(s => {
            const tr = document.createElement('tr');
            tr.className = 'an-skel';
            tr.dataset.symbol = s;
            tr.innerHTML = `<td><span class="sym">${esc(s)}</span></td><td colspan="20">esperando…</td>`;
            tbody.appendChild(tr);
            rows[s] = tr;
        });
        let done = 0;
        const t0 = Date.now();
        for (const s of symbols) {
            rows[s].querySelector('td:last-child').textContent = 'consultando…';
            progress.textContent = `Analizando ${done + 1} de ${symbols.length}: ${s}…` +
                (Date.now() - t0 > 8000 ? ' (la API gratuita permite pocas consultas por minuto; lo ya consultado hoy carga al instante)' : '');
            try {
                const resp = await fetch(url + encodeURIComponent(s), { headers: { 'Accept': 'application/json' } });
                if (resp.status === 401) { location.href = '/Login'; return; }
                const data = await resp.json();
                const tr = document.createElement('tr');
                tr.dataset.symbol = s;
                tr.innerHTML = render(data, s);
                rows[s].replaceWith(tr);
                rows[s] = tr;
                if (key) { cache.rows[s] = tr.innerHTML; store.set(key, cache); }
                if (onEach) onEach(data, s);
            } catch (e) {
                rows[s].querySelector('td:last-child').textContent = 'error al consultar';
            }
            done++;
        }
        progress.textContent = `Listo: ${done} activos analizados. Tocá una fila para ver la ficha completa.`;
    }

    function sortable(table) {
        table.querySelectorAll('th[data-k]').forEach((th, idx) => {
            th.addEventListener('click', () => {
                const dir = th.dataset.dir === 'desc' ? 'asc' : 'desc';
                table.querySelectorAll('th').forEach(h => delete h.dataset.dir);
                th.dataset.dir = dir;
                const body = table.tBodies[0];
                const cellIdx = Array.from(th.parentNode.children).indexOf(th);
                const val = (tr) => {
                    const td = tr.children[cellIdx];
                    if (!td) return -Infinity;
                    const raw = td.dataset.v;
                    if (raw === undefined || raw === '') return dir === 'desc' ? -Infinity : Infinity;
                    const n = parseFloat(raw);
                    return isNaN(n) ? raw : n;
                };
                Array.from(body.rows).sort((a, b) => {
                    const x = val(a), y = val(b);
                    const r = typeof x === 'string' ? String(x).localeCompare(String(y)) : x - y;
                    return dir === 'asc' ? r : -r;
                }).forEach(tr => body.appendChild(tr));
            });
        });
    }

    return { num, pct, tone, signTone, esc, minibar, loadRows, sortable, rememberList, backLink };
})();
