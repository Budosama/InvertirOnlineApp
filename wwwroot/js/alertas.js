// Alertas de precio: se guardan en este navegador y se revisan cada 2 minutos mientras CapitalLoop
// esté abierto en alguna pestaña. Avisan con un cartel en la página y, si diste permiso, con una
// notificación del sistema.
window.Alertas = (function () {
    const user = document.querySelector('meta[name="cl-user"]')?.content || 'anon';
    const KEY = 'cl.alerts.v1.' + user, LAST = 'cl.alerts.last.' + user;
    const EVERY = 120e3;
    let lastPrices = null;

    const load = () => { try { const a = JSON.parse(localStorage.getItem(KEY) || '[]'); return Array.isArray(a) ? a : []; } catch { return []; } };
    const store = list => { try { localStorage.setItem(KEY, JSON.stringify(list)); } catch { } badge(); document.dispatchEvent(new CustomEvent('alertas:change')); };
    const active = () => load().filter(a => !a.disparada);

    function add(a) {
        const list = load();
        list.push({ id: Date.now().toString(36) + Math.random().toString(36).slice(2, 6), creada: new Date().toISOString(), disparada: null, ...a });
        store(list); check(true);
    }
    const remove = id => store(load().filter(a => a.id !== id));
    const rearm = id => { store(load().map(a => a.id === id ? { ...a, disparada: null, vista: false } : a)); check(true); };
    const markSeen = () => store(load().map(a => a.disparada ? { ...a, vista: true } : a));

    /** Precio actual de una alerta a partir de la respuesta de /api/precios. */
    function priceOf(a, px) {
        if (!px) return null;
        if (a.tipo === 'iol') return px.iol?.[a.sym]?.p ?? null;
        if (a.tipo === 'cripto') return px.cripto?.[a.sym] ?? null;
        if (a.tipo === 'dolar') return px.dolar?.[a.sym] ?? null;
        return null;
    }

    async function fetchPrices(list) {
        const iol = [...new Set(list.filter(a => a.tipo === 'iol').map(a => a.sym))].join(',');
        const cr = [...new Set(list.filter(a => a.tipo === 'cripto').map(a => a.sym))].join(',');
        const r = await fetch(`/api/precios?iol=${encodeURIComponent(iol)}&cripto=${encodeURIComponent(cr)}`, { headers: { Accept: 'application/json' } });
        if (!r.ok) throw new Error(r.status);
        lastPrices = await r.json();
        return lastPrices;
    }

    const fmt = (a, v) => (a.tipo === 'cripto' ? 'US$ ' : a.moneda === 'USD' ? 'US$ ' : '$ ') + v.toLocaleString('es-AR', { maximumFractionDigits: v < 10 ? 4 : 2 });

    /** Revisa las alertas activas. force: ignora el intervalo mínimo entre consultas. */
    async function check(force) {
        const list = active();
        if (!list.length) return null;
        const now = Date.now();
        const last = +localStorage.getItem(LAST) || 0;
        if (!force && now - last < EVERY - 5e3) return lastPrices;
        try { localStorage.setItem(LAST, now); } catch { }
        let px;
        try { px = await fetchPrices(load()); } catch { return null; }   // también las ya cumplidas, para mostrar su precio
        const all = load(); let fired = [];
        for (const a of all) {
            if (a.disparada) continue;
            const p = priceOf(a, px);
            if (p == null) continue;
            if ((a.cond === 'sube' && p >= a.precio) || (a.cond === 'baja' && p <= a.precio)) {
                a.disparada = { fecha: new Date().toISOString(), precio: p };
                fired.push(a);
            }
        }
        if (fired.length) { store(all); fired.forEach(notify); }
        document.dispatchEvent(new CustomEvent('alertas:precios', { detail: px }));
        return px;
    }

    function notify(a) {
        const title = `${a.nombre || a.sym} ${a.cond === 'sube' ? 'subió a' : 'bajó a'} ${fmt(a, a.disparada.precio)}`;
        const body = `Tu alerta: ${a.cond === 'sube' ? 'llegar a' : 'bajar a'} ${fmt(a, a.precio)}${a.nota ? ' — ' + a.nota : ''}`;
        toast(title, body);
        try {
            if ('Notification' in window && Notification.permission === 'granted') {
                const n = new Notification(title, { body, tag: 'cl-' + a.id, icon: '/favicon.svg' });
                n.onclick = () => { window.focus(); location.href = '/Alertas'; };
            }
        } catch { }
    }

    function toast(title, body) {
        let box = document.getElementById('clToasts');
        if (!box) { box = document.createElement('div'); box.id = 'clToasts'; box.setAttribute('role', 'status'); box.setAttribute('aria-live', 'polite'); document.body.appendChild(box); }
        const t = document.createElement('div');
        t.className = 'cl-toast';
        t.innerHTML = `<i class="fas fa-bell" aria-hidden="true"></i><div><strong></strong><p></p><a href="/Alertas">Ver alertas</a></div><button type="button" aria-label="Cerrar">×</button>`;
        t.querySelector('strong').textContent = title;
        t.querySelector('p').textContent = body;
        t.querySelector('button').onclick = () => t.remove();
        box.appendChild(t);
        setTimeout(() => t.classList.add('out'), 15000);
        setTimeout(() => t.remove(), 15600);
    }

    /** Número en el menú: alertas disparadas que todavía no viste. */
    function badge() {
        const n = load().filter(a => a.disparada && !a.vista).length;
        document.querySelectorAll('[data-alert-badge]').forEach(el => { el.textContent = n || ''; el.hidden = !n; });
    }

    document.addEventListener('DOMContentLoaded', () => {
        badge();
        check(false);
        setInterval(() => { if (document.visibilityState === 'visible') check(false); }, EVERY);
        document.addEventListener('visibilitychange', () => { if (document.visibilityState === 'visible') check(false); });
    });
    // Si otra pestaña cambia las alertas, actualizar el contador
    window.addEventListener('storage', e => { if (e.key === KEY) { badge(); document.dispatchEvent(new CustomEvent('alertas:change')); } });

    return { load, add, remove, rearm, check, markSeen, priceOf, fetchPrices, fmt, get prices() { return lastPrices; } };
})();
