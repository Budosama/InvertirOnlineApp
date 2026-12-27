// Historial del portafolio: una foto por día guardada en este navegador (localStorage).
// Cada foto: { d: 'AAAA-MM-DD', v: valor en pesos, c: costo (lo invertido) en pesos, m: dólar MEP }.
window.Historial = (function () {
    const key = user => 'cl.hist.v1.' + (user || 'anon');
    function load(user) {
        try { const a = JSON.parse(localStorage.getItem(key(user)) || '[]'); return Array.isArray(a) ? a.filter(x => x && x.d && x.v > 0) : []; }
        catch { return []; }
    }
    function store(user, list) {
        try { localStorage.setItem(key(user), JSON.stringify(list)); return true; } catch { return false; }
    }
    function today() {
        // Fecha de Argentina (UTC-3), para que la foto de la noche no caiga en el día siguiente
        const d = new Date(Date.now() - 3 * 3600e3);
        return d.toISOString().slice(0, 10);
    }
    /** Guarda (o reemplaza) la foto de hoy. */
    function save(user, snap) {
        if (!snap || !(snap.v > 0)) return load(user);
        const list = load(user).filter(x => x.d !== today());
        list.push({ d: today(), v: Math.round(snap.v * 100) / 100, c: Math.round((snap.c || 0) * 100) / 100, m: snap.m || null });
        list.sort((a, b) => a.d < b.d ? -1 : 1);
        store(user, list.slice(-3650));
        return list;
    }
    /** Toma la foto desde un elemento con data-user, data-v, data-c y data-m. */
    function saveFrom(el) {
        if (!el) return;
        const n = s => { const v = parseFloat(s); return isFinite(v) ? v : null; };
        save(el.dataset.user, { v: n(el.dataset.v), c: n(el.dataset.c), m: n(el.dataset.m) });
    }
    /**
     * Rendimiento que no depende de los aportes ni retiros: cada día compara el valor con el del día
     * anterior, descontando la plata que entró o salió (la variación del costo).
     */
    function twr(list, usd) {
        const out = []; let acc = 1;
        for (let i = 0; i < list.length; i++) {
            const p = list[i];
            const val = usd ? (p.m ? p.v / p.m : null) : p.v;
            if (i === 0 || val == null) { out.push({ d: p.d, r: (acc - 1) * 100 }); continue; }
            const q = list[i - 1];
            const prev = usd ? (q.m ? q.v / q.m : null) : q.v;
            const flujo = usd ? (p.m ? (p.c - q.c) / p.m : 0) : (p.c - q.c);
            if (prev > 0) acc *= (val - flujo) / prev;
            out.push({ d: p.d, r: (acc - 1) * 100 });
        }
        return out;
    }
    return { load, save, saveFrom, store, twr, key };
})();
