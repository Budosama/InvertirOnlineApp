// Exportar tablas a Excel y PDF, del lado del navegador (no consume consultas a ninguna API).
window.Exporter = (function () {
    const LIBS = {
        xlsx: ['https://cdnjs.cloudflare.com/ajax/libs/xlsx/0.18.5/xlsx.full.min.js'],
        pdf: ['https://cdnjs.cloudflare.com/ajax/libs/jspdf/2.5.1/jspdf.umd.min.js',
              'https://cdnjs.cloudflare.com/ajax/libs/jspdf-autotable/3.8.2/jspdf.plugin.autotable.min.js'],
    };
    const loaded = {};
    function load(src) {
        if (!loaded[src]) loaded[src] = new Promise((ok, fail) => {
            const s = document.createElement('script');
            s.src = src; s.onload = ok; s.onerror = () => fail(new Error('No se pudo cargar ' + src));
            document.head.appendChild(s);
        });
        return loaded[src];
    }
    async function need(kind) {
        if (kind === 'xlsx' && window.XLSX) return;
        if (kind === 'pdf' && window.jspdf && window.jspdf.jsPDF.API.autoTable) return;
        for (const src of LIBS[kind]) await load(src); // en orden: autotable necesita jsPDF
    }

    const clean = (s) => String(s ?? '').replace(/\s+/g, ' ').trim();
    /** "+43,5%" → 43.5 ; "1.529,80" → 1529.8 ; "$ 1.200" → 1200 ; texto → null */
    function parseNum(t) {
        const s = t.replace(/[$\s]|USD|ARS/g, '').replace(/%$/, '');
        if (!/^[+\-−]?\d[\d.,]*$/.test(s)) return null;
        let x = s.replace('−', '-');
        if (x.includes(',')) x = x.replace(/\./g, '').replace(',', '.');          // 1.529,80
        else if (/^[+-]?\d{1,3}(\.\d{3})+$/.test(x)) x = x.replace(/\./g, ''); // 1.788.000
        // si no, el punto es decimal (algunas columnas vienen como 26.90)
        const n = parseFloat(x);
        return isNaN(n) ? null : n;
    }
    function tone(td) {
        const el = td.matches('[class*="t-"],.text-success,.text-danger,.text-warning,.text-info') ? td
            : td.querySelector('[class*="t-"],.text-success,.text-danger,.text-warning,.text-info');
        if (!el) return null;
        const c = el.className;
        if (/t-good|text-success/.test(c)) return 'good';
        if (/t-bad|text-danger/.test(c)) return 'bad';
        if (/t-warn|text-warning/.test(c)) return 'warn';
        if (/text-info/.test(c)) return 'info';
        return null;
    }

    /**
     * Lee la tabla como se ve en pantalla. Si una columna tiene texto secundario (la línea chica de abajo),
     * sale en una columna aparte "… (detalle)". La primera columna de los listados se parte en símbolo y nombre.
     */
    function read(table, skipCols) {
        const ths = [...table.tHead.rows[0].cells];
        const keep = ths.map((th, i) => !(skipCols || []).includes(i));
        const rows = [...table.tBodies[0].rows].filter(r => !r.classList.contains('an-skel') && r.offsetParent !== null);
        const hasDetail = ths.map((_, i) => rows.some(r => r.cells[i] && r.cells[i].querySelector('.nm')));
        const head = [];
        ths.forEach((th, i) => {
            if (!keep[i]) return;
            const h = clean(th.textContent).replace(/[↑↓]/g, '').trim();
            head.push(h);
            if (hasDetail[i]) head.push(i === 0 ? 'Nombre' : h + ' (detalle)');
        });
        const body = rows.map(r => {
            // columnas virtuales, contando los colspan (filas con error ocupan varias)
            const v = [];
            [...r.cells].forEach(td => { for (let k = 0; k < (td.colSpan || 1); k++) v.push({ td, first: k === 0 }); });
            const out = [];
            ths.forEach((_, i) => {
                if (!keep[i]) return;
                const e = v[i];
                if (!e || !e.first) { out.push({ t: '' }); if (hasDetail[i]) out.push({ t: '' }); return; }
                const c = e.td.cloneNode(true);
                const nm = [...c.querySelectorAll('.nm')].map(x => clean(x.textContent)).join(' ');
                c.querySelectorAll('.nm').forEach(x => x.remove());
                const t = clean(c.textContent);
                out.push({ t, n: parseNum(t), pct: /%$/.test(t), tone: tone(e.td) });
                if (hasDetail[i]) out.push({ t: nm });
            });
            return out;
        });
        return { head, body };
    }

    async function excel(table, { filename, sheet, skipCols }) {
        await need('xlsx');
        const { head, body } = read(table, skipCols);
        const aoa = [head, ...body.map(r => r.map(c => c.n ?? c.t))];
        const ws = XLSX.utils.aoa_to_sheet(aoa);
        body.forEach((r, ri) => r.forEach((c, ci) => {
            if (c.n === null || c.n === undefined) return;
            const cell = ws[XLSX.utils.encode_cell({ r: ri + 1, c: ci })];
            const m = /[.,](\d+)\s*%?$/.exec(c.t.replace(/\s/g, '')); const dec = m && !(/^\d{3}$/.test(m[1]) && !c.t.includes(',')) ? m[1].length : 0;
            const base = dec ? '#,##0.' + '0'.repeat(dec) : '#,##0';
            if (cell) cell.z = c.pct ? base + '"%"' : base;
        }));
        ws['!cols'] = head.map((h, i) => ({ wch: Math.min(48, Math.max(h.length, ...aoa.slice(1).map(r => String(r[i] ?? '').length)) + 2) }));
        ws['!autofilter'] = { ref: XLSX.utils.encode_range({ s: { r: 0, c: 0 }, e: { r: body.length, c: head.length - 1 } }) };
        const wb = XLSX.utils.book_new();
        XLSX.utils.book_append_sheet(wb, ws, (sheet || 'Datos').slice(0, 31));
        XLSX.writeFile(wb, filename + '.xlsx');
    }

    // Helvetica de jsPDF no tiene algunos signos
    const pdfText = (s) => String(s ?? '').replace(/−/g, '-').replace(/≈/g, '~').replace(/≤/g, '<=').replace(/≥/g, '>=').replace(/[→]/g, '->').replace(/×/g, 'x');
    const TONES = { good: [21, 130, 90], bad: [194, 59, 51], warn: [168, 109, 10], info: [42, 118, 184] };

    async function pdf(table, { filename, title, subtitle, summary, skipCols, detailCols }) {
        await need('pdf');
        const { jsPDF } = window.jspdf;
        const data = read(table, skipCols);
        // En PDF la columna de detalle solo se deja para el nombre (si no, la tabla no entra)
        const keepIdx = data.head.map((h, i) => i).filter(i => !/\(detalle\)$/.test(data.head[i]) || (detailCols || []).includes(data.head[i]));
        const head = keepIdx.map(i => pdfText(data.head[i]));
        const body = data.body.map(r => keepIdx.map(i => r[i] || { t: '' }));

        const doc = new jsPDF({ orientation: head.length > 7 ? 'landscape' : 'portrait', unit: 'pt', format: 'a4' });
        const W = doc.internal.pageSize.getWidth();
        doc.setFont('helvetica', 'bold'); doc.setFontSize(18); doc.setTextColor(24, 35, 58);
        doc.text(pdfText(title), 40, 48);
        doc.setFont('helvetica', 'normal'); doc.setFontSize(9); doc.setTextColor(93, 106, 128);
        const when = new Date().toLocaleString('es-AR', { dateStyle: 'short', timeStyle: 'short', hour12: false });
        doc.text(pdfText(`${subtitle ? subtitle + '  |  ' : ''}Generado el ${when} con CapitalLoop`), 40, 64);
        let y = 80;
        if (summary && summary.length) {
            doc.autoTable({
                startY: y, theme: 'plain', margin: { left: 40, right: 40 },
                head: [summary.map(s => pdfText(s[0]))], body: [summary.map(s => pdfText(s[1]))],
                styles: { fontSize: 9, cellPadding: { top: 2, bottom: 2, left: 0, right: 10 } },
                headStyles: { textColor: [93, 106, 128], fontStyle: 'normal' }, bodyStyles: { fontStyle: 'bold', fontSize: 11, textColor: [24, 35, 58] },
            });
            y = doc.lastAutoTable.finalY + 14;
        }
        doc.autoTable({
            startY: y, margin: { left: 40, right: 40, bottom: 40 },
            head: [head], body: body.map(r => r.map(c => pdfText(c.t))),
            styles: { font: 'helvetica', fontSize: head.length > 10 ? 7.5 : 8.5, cellPadding: 4, lineColor: [221, 227, 234], lineWidth: { bottom: .5 }, textColor: [24, 35, 58] },
            headStyles: { fillColor: [23, 34, 58], textColor: 255, fontStyle: 'bold' },
            alternateRowStyles: { fillColor: [246, 248, 250] },
            columnStyles: { 0: { fontStyle: 'bold' } },
            didParseCell: (h) => {
                if (h.section !== 'body') return;
                const c = body[h.row.index][h.column.index];
                if (c && c.n !== null && c.n !== undefined) h.cell.styles.halign = 'right';
                if (c && c.tone) h.cell.styles.textColor = TONES[c.tone];
            },
            didDrawPage: () => {
                doc.setFontSize(8); doc.setTextColor(140);
                doc.text(pdfText('Información orientativa, no es una recomendación de inversión.'), 40, doc.internal.pageSize.getHeight() - 20);
                doc.text(String(doc.internal.getNumberOfPages()), W - 40, doc.internal.pageSize.getHeight() - 20, { align: 'right' });
            },
        });
        doc.save(filename + '.pdf');
    }

    /** Conecta botones con data-export="xlsx|pdf" a una tabla. */
    function bind(container, table, opts) {
        container.querySelectorAll('[data-export]').forEach(btn => btn.addEventListener('click', async () => {
            const label = btn.innerHTML;
            btn.disabled = true; btn.innerHTML = 'Generando…';
            const date = new Date().toISOString().slice(0, 10);
            const o = { ...opts, filename: `${opts.filename}_${date}` };
            try { btn.dataset.export === 'pdf' ? await pdf(table, o) : await excel(table, o); }
            catch (e) { console.error(e); btn.innerHTML = 'No se pudo generar'; await new Promise(r => setTimeout(r, 2500)); }
            finally { btn.disabled = false; btn.innerHTML = label; }
        }));
    }

    return { excel, pdf, bind, read };
})();
