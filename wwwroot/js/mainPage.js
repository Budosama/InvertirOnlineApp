$(document).ready(function () {
    // Usar la variable valorizadoPorTipo que se pasa desde el servidor
    if (valorizadoPorTipo && valorizadoPorTipo.length > 0) {
        var labels = valorizadoPorTipo.map(item => item.Tipo || "Sin Tipo");
        var dataValorizado = valorizadoPorTipo.map(item => item.ValorizadoTotal);

        // Crear gráfico de dona
        crearGraficoDona('graficoDonaMainPage', labels, dataValorizado, "Sin Tipo");

        // Lógica para los activos
        for (var i = 0; i < informePorTipo.length; i++) {
            var grupo = informePorTipo[i];
            var tipoActivo = grupo[0].titulo?.tipo;
            var labels = grupo.map(item => item.titulo?.simbolo);
            var dataValorizado = grupo.map(item => item.valorizado);

            // Crear gráfico de dona para este tipo de activo
            crearGraficoDona("graficoDona'" + tipoActivo + "'", labels, dataValorizado, tipoActivo);
        }   
    }

    // Función para establecer el valor de TNA en el input
    $('#banco').on('change', function() {
        var valorSeleccionado = $(this).val(); // Obtener el valor seleccionado
        var tnaClientes = (parseFloat(valorSeleccionado.replace(',', '.')) * 100).toFixed(2); // Convertir a porcentaje y limitar a 2 decimales
        $('#tna').val(tnaClientes); // Rellenar el input de TNA
    });  
    
});

function enviarSimbolo(simbolo, operacionesJson) {
    var operaciones = JSON.parse(operacionesJson);
    var operacionesFiltradas = operaciones
        .filter(o => o.simbolo === simbolo)
        .sort((a, b) => new Date(a.fechaOrden) - new Date(b.fechaOrden));

    // Establecer el símbolo seleccionado en el campo oculto
    document.getElementById("simboloSeleccionado").value = simbolo;

    const tbody = $('#operacionesTableBody');
    tbody.empty(); // Limpiar el tbody

    let totalInvertido = 0;

    // Llenar la tabla con las operaciones filtradas
    operacionesFiltradas.forEach(operacion => {
        const fechaOrden = operacion.fechaOrden ? 
            new Date(operacion.fechaOrden).toLocaleDateString("es-AR", {
                day: '2-digit',
                month: '2-digit',
                year: 'numeric'
            }).replace(/\//g, '-') : '-'; // Formato dd-MM-yyyy

        if(operacion.monto >= operacion.montoOperado * 100){
            operacion.monto /= 100;
        }

        if (operacion.tipo.toUpperCase() === "COMPRA") {
            totalInvertido += operacion.monto || 0;
        } else if (operacion.tipo.toUpperCase() === "VENTA") {
            totalInvertido -= operacion.montoOperado || 0;
        }   
        
        const row = `<tr>
            <td>${fechaOrden}</td>
            <td>${operacion.tipo ? operacion.tipo.toUpperCase() : '-'}</td>
            <td>${operacion.estado ? operacion.estado.toUpperCase() : '-'}</td>
            <td>${operacion.simbolo || '-'}</td>
            <td>${operacion.cantidadOperada ? operacion.cantidadOperada.toFixed(0) : '-'}</td>
            <td>${operacion.precioOperado ? operacion.precioOperado.toLocaleString("es-AR", { style: 'currency', currency: 'ARS' }) : '-'}</td>
            <td>${(operacion.monto && operacion.tipo == "Compra") ? operacion.monto.toLocaleString("es-AR", { style: 'currency', currency: 'ARS' }) : '-'}</td>
            <td>${operacion.montoOperado ? operacion.montoOperado.toLocaleString("es-AR", { style: 'currency', currency: 'ARS' }) : '-'}</td>
            <td>${(operacion.montoOperado && operacion.tipo == "Compra") ? (operacion.monto - operacion.montoOperado).toLocaleString("es-AR", { style: 'currency', currency: 'ARS' }) : '-'}</td>
        </tr>`;
        tbody.append(row);

        document.getElementById("totalInvertido").textContent = totalInvertido.toLocaleString("es-AR", { style: 'currency', currency: 'ARS' });
    });    
}

const ars = (v) => Number(v).toLocaleString('es-AR', { style: 'currency', currency: 'ARS' });

function abrirCalculadora(simbolo, cantidad, ppc, ultimoPrecio) {
    cantidad = Number(cantidad); ppc = Number(ppc); ultimoPrecio = Number(ultimoPrecio);
    document.getElementById('simboloSeleccionado').value = simbolo;
    document.getElementById('cantidadActual').value = cantidad;
    document.getElementById('ppc').value = ppc;
    document.getElementById('ultimoPrecio').value = ultimoPrecio;

    document.getElementById('verSimbolo').textContent = simbolo;
    document.getElementById('verCantidadActual').textContent = cantidad.toLocaleString('es-AR', { maximumFractionDigits: 2 });
    document.getElementById('verPPC').textContent = ars(ppc);
    document.getElementById('verUltimoPrecio').textContent = ars(ultimoPrecio);
    const actual = ppc > 0 ? (ultimoPrecio / ppc - 1) * 100 : 0;
    document.getElementById('verGananciaActual').textContent = actual.toLocaleString('es-AR', { maximumFractionDigits: 2 }) + ' %';
    document.getElementById('verSimboloSeleccionado').textContent = simbolo;
    document.getElementById('resultadoCalculo').classList.add('d-none');
    document.getElementById('calcMensaje').textContent = '';
}

/**
 * Cuántas unidades comprar al precio actual para que la ganancia total de la posición sea la deseada.
 * Comprar al precio actual acerca tu ganancia total a 0 %: sirve para promediar una pérdida o para diluir una ganancia.
 */
function calcularAccionesAdicionales() {
    const C = parseFloat(document.getElementById('cantidadActual').value);
    const ppc = parseFloat(document.getElementById('ppc').value);
    const P = parseFloat(document.getElementById('ultimoPrecio').value);
    const g = parseFloat(String(document.getElementById('gananciaDeseada').value).replace(',', '.')) / 100;
    const msg = document.getElementById('calcMensaje');
    const res = document.getElementById('resultadoCalculo');
    res.classList.add('d-none');
    msg.textContent = '';

    if (isNaN(g)) { msg.textContent = 'Escribí la ganancia total que querés lograr, en %.'; return; }
    const actual = P / ppc - 1;
    const q = g !== 0 ? C * (P - (1 + g) * ppc) / (g * P) : -1;
    if (!(q > 0) || !isFinite(q)) {
        msg.textContent = `Comprando a ${ars(P)} tu ganancia total se acerca a 0 % (hoy es ${(actual * 100).toLocaleString('es-AR', { maximumFractionDigits: 2 })} %). ` +
            'Para llegar a ese número hace falta que suba el precio, no comprar más.';
        return;
    }
    const acciones = Math.ceil(q);
    document.getElementById('accionesAComprar').textContent = acciones.toLocaleString('es-AR');
    document.getElementById('verUltimoPrecioAComprar').textContent = ars(P);
    document.getElementById('totalAInvertir').textContent = ars(acciones * P);
    res.classList.remove('d-none');
}

function toggleAllColumnsVisibility() {
    const columnClasses = ['cantidad', 'ganancia', 'valorizado'];
    const ojito = document.getElementById('ojito-general');
    const additionalValues = document.querySelectorAll('.ocultable');

    // Ocultar/mostrar valores en las columnas de la tabla
    columnClasses.forEach(className => {
        const cells = document.querySelectorAll(`.${className}`);
        cells.forEach(cell => {
            if (cell.dataset.originalValue === undefined) {
                cell.dataset.originalValue = cell.textContent;
                cell.textContent = '***';
            } else {
                cell.textContent = cell.dataset.originalValue;
                delete cell.dataset.originalValue;
            }
        });
    });

    // Ocultar/mostrar valores adicionales
    additionalValues.forEach(value => {
        if (value.dataset.originalValue === undefined) {
            value.dataset.originalValue = value.textContent;
            value.textContent = '***';
        } else {
            value.textContent = value.dataset.originalValue;
            delete value.dataset.originalValue;
        }
    });

    // Alternar icono del ojito
    ojito.classList.toggle('fa-eye');
    ojito.classList.toggle('fa-eye-slash');
}