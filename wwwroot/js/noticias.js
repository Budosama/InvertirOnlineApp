// Noticias del portafolio: pide cada activo al servidor (de a 3) y arma el resumen "Para mirar primero".
(function () {
    const list = document.getElementById('nwList');
    if (!list) return;
    const sections = [...list.querySelectorAll('.nw-asset')];
    const bar = document.getElementById('nwBar'), status = document.getElementById('nwStatus');
    const esc = (s) => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
    const rtf = new Intl.RelativeTimeFormat('es', { numeric: 'auto' });
    const ago = (iso) => {
        const d = (new Date(iso) - Date.now()) / 1000;
        const a = Math.abs(d);
        if (a < 3600) return rtf.format(Math.round(d / 60), 'minute');
        if (a < 86400) return rtf.format(Math.round(d / 3600), 'hour');
        if (a < 86400 * 30) return rtf.format(Math.round(d / 86400), 'day');
        return new Date(iso).toLocaleDateString('es-AR');
    };
    const fecha = (iso) => new Date(iso).toLocaleDateString('es-AR', { day: '2-digit', month: '2-digit', timeZone: 'UTC' });
    const results = {};
    let done = 0;

    function render(sec, r) {
        sec.classList.remove('loading');
        sec.dataset.tone = r.tone;
        sec.dataset.sec = r.filings.length ? '1' : '';
        sec.dataset.watch = (r.tone === 'neg' || r.atencion || (r.tone === 'mix' && +sec.dataset.peso >= 5)) ? '1' : '';
        sec.dataset.text = (sec.dataset.symbol + ' ' + sec.dataset.name + ' ' + r.topics.join(' ') + ' ' + r.items.map(i => i.title).join(' ')).toLowerCase();
        const tone = sec.querySelector('.nw-tone');
        tone.textContent = r.label;
        tone.className = 'nw-tone ' + r.tone;
        sec.querySelector('.nw-summary').innerHTML = esc(r.summary) +
            (r.topics.length ? ' ' + r.topics.map(t => `<span class="nw-topic">${esc(t)}</span>`).join('') : '');
        const items = r.items.length
            ? r.items.map(i => `<li class="nw-item ${i.tone}">
                    <span class="nw-dot" title="${i.tone === 'pos' ? 'Tono positivo' : i.tone === 'neg' ? 'Tono negativo' : 'Tono neutro'}"></span>
                    <div><a href="${esc(i.url)}" target="_blank" rel="noopener"${i.original ? ` title="Título original: ${esc(i.original)}"` : ''}>${esc(i.title)}</a>
                    <span class="nw-meta">${esc(i.source)}${i.source ? ', ' : ''}${ago(i.date)}${i.original ? ', traducido' : ''}${i.tags.length ? '; ' + i.tags.map(esc).join(', ') : ''}</span></div></li>`).join('')
            : '<li class="nw-none">Sin noticias en los últimos 14 días.</li>';
        const filings = r.filings.length
            ? `<div class="nw-sec"><h3>Avisos oficiales (SEC)</h3><ul>${r.filings.map(f => `<li class="${f.atencion ? 'att' : ''}">
                    <span class="nw-fdate">${fecha(f.date)}</span>
                    <a href="${esc(f.url)}" target="_blank" rel="noopener">${esc(f.text)}</a> <span class="nw-form">${esc(f.form)}</span>
                    ${f.atencion ? '<span class="nw-att">Para revisar</span>' : ''}</li>`).join('')}</ul></div>`
            : '';
        sec.querySelector('.nw-body').innerHTML = `<ul class="nw-items">${items}</ul>${filings}`;
        if (r.english && !r.translated) sec.querySelector('.nw-items').setAttribute('lang', 'en');
    }

    function fail(sec) {
        sec.classList.remove('loading');
        sec.querySelector('.nw-summary').textContent = 'No se pudieron traer las noticias de este activo. Recargá en unos minutos.';
        sec.querySelector('.nw-body').innerHTML = '';
    }

    function watchList() {
        const w = sections.filter(s => s.dataset.watch === '1').sort((a, b) => b.dataset.peso - a.dataset.peso);
        const box = document.getElementById('nwWatch');
        const ul = document.getElementById('nwWatchList');
        if (!w.length) {
            box.hidden = false;
            ul.innerHTML = '<li>Nada que llame la atención: no hay noticias mayormente negativas ni avisos oficiales delicados.</li>';
            return;
        }
        box.hidden = false;
        ul.innerHTML = w.map(s => {
            const r = results[s.dataset.symbol];
            const why = [r.tone === 'neg' ? 'noticias mayormente negativas' : r.tone === 'mix' ? 'noticias mixtas' : null,
                r.atencion ? 'un aviso oficial para revisar' : null].filter(Boolean).join(' y ');
            const label = s.dataset.symbol === 'RENTA_FIJA_AR' ? 'Renta fija' : s.dataset.symbol;
            return `<li><a href="#nw-${esc(s.dataset.symbol)}">${esc(label)}</a> <span>(${(+s.dataset.peso).toLocaleString('es-AR', { maximumFractionDigits: 1 })} % de la cartera): ${why}.</span></li>`;
        }).join('');
    }

    async function load(sec) {
        const q = new URLSearchParams({ handler: 'Asset', symbol: sec.dataset.symbol, name: sec.dataset.name, kind: sec.dataset.kind });
        try {
            const r = await fetch('/Noticias?' + q);
            if (r.status === 401) { location.href = '/Login?expired=1'; return; }
            if (!r.ok) throw new Error(r.status);
            const d = await r.json();
            results[sec.dataset.symbol] = d;
            render(sec, d);
        } catch (e) { fail(sec); }
        done++;
        bar.style.width = (done / sections.length * 100) + '%';
        status.textContent = done < sections.length ? `Buscando noticias: ${done} de ${sections.length} activos…` : `Noticias de ${sections.length} activos, de los últimos 14 días.`;
        if (done === sections.length) { document.getElementById('nwTop').classList.add('ready'); watchList(); applyFilter(); }
    }

    let i = 0;
    const worker = async () => { while (i < sections.length) await load(sections[i++]); };
    Promise.all([worker(), worker(), worker()]);

    // ---- filtros ----
    let filter = '', query = '';
    function applyFilter() {
        sections.forEach(s => {
            const okF = !filter || (filter === 'watch' ? s.dataset.watch === '1' : filter === 'sec' ? s.dataset.sec === '1' : s.dataset.tone === filter);
            const okQ = !query || (s.dataset.text || (s.dataset.symbol + ' ' + s.dataset.name).toLowerCase()).includes(query);
            s.hidden = !(okF && okQ);
        });
    }
    document.getElementById('nwFilter').addEventListener('click', (e) => {
        const b = e.target.closest('button[data-f]'); if (!b) return;
        filter = b.dataset.f;
        document.querySelectorAll('#nwFilter button').forEach(x => x.setAttribute('aria-pressed', String(x === b)));
        applyFilter();
    });
    document.getElementById('nwSearch').addEventListener('input', (e) => { query = e.target.value.trim().toLowerCase(); applyFilter(); });
})();
