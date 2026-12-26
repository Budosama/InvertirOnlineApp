function crearGraficoDona(canvasId, labels, data, tiposActivos) {
    const ctx = document.getElementById(canvasId);

    if (ctx) {
        const datosOrdenados = labels.map((label, index) => ({
            label: label,
            value: data[index],
            tipo: tiposActivos
        }));

        datosOrdenados.sort((a, b) => b.value - a.value);

        const labelsOrdenados = datosOrdenados.map(item => item.label);
        const dataOrdenados = datosOrdenados.map(item => item.value);
        const tiposOrdenados = datosOrdenados.map(item => item.tipo);

        // Paleta del sistema visual (se ajusta al tema claro u oscuro)
        const dark = document.documentElement.classList.contains('theme-dark');
        const paleta = dark
            ? ['#6cb4ee', '#f0b54a', '#3fca8d', '#a78bfa', '#f08a7e', '#4fd1c5', '#93a0b8', '#e879b9', '#c3d66c', '#7d8fe8']
            : ['#2a76b8', '#c98a1b', '#15825a', '#7c5cc4', '#d0614f', '#1f9e95', '#64748b', '#c2508f', '#7f9a22', '#4c62c9'];
        const colores = dataOrdenados.map((_, i) => paleta[i % paleta.length]);
        const css = (n) => getComputedStyle(document.documentElement).getPropertyValue(n).trim();

        new Chart(ctx, {
            type: 'doughnut',
            data: {
                labels: labelsOrdenados,
                datasets: [{
                    label: 'Tipos Activos',
                    data: dataOrdenados,
                    borderWidth: 2,
                    borderColor: css('--c-surface') || '#fff',
                    hoverOffset: 6,
                    backgroundColor: colores
                }]
            },
            options: {
                cutout: '64%',
                animation: { animateRotate: true, duration: 900, easing: 'easeOutCubic' },
                plugins: {
                    legend: { position: 'bottom', labels: { color: css('--c-muted'), boxWidth: 10, boxHeight: 10, padding: 12, font: { family: 'Archivo', size: 12 } } },
                    tooltip: {
                        callbacks: {
                            label: function (tooltipItem) {
                                let total = dataOrdenados.reduce((a, b) => a + b, 0);
                                let porcentaje = ((tooltipItem.raw / total) * 100).toFixed(2);
                                return `${tooltipItem.label}: ${porcentaje}% (${tooltipItem.raw})`;
                            }
                        }
                    },
                    datalabels: {
                        color: '#fff',
                        formatter: function (value, context) {
                            let total = context.chart.data.datasets[0].data.reduce((a, b) => a + b, 0);
                            let porcentaje = ((value / total) * 100).toFixed(2);
                            return `${porcentaje}%`;
                        }
                    }
                }
            }
        });
    } else {
        console.log("No se encontró el contenedor " + canvasId);
    }
}