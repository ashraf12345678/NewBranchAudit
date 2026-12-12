// 2026-10-21: «ملخص المبيعات» — the Chart.js charts (stacked daily by channel, trend vs previous period, apps waterfall,
// payment donut, KPI sparklines). Data = #sl-chart-data, written by the server from ISalesMetricsService (never computed
// here). Colours = site.css tokens read at draw time (series --rgb-chan-* / --rgb-pay-* / --rgb-app-*), so the charts are
// rebuilt on «raqib:themechange» and after every filter swap («sales:swapped»). Marks: 2px surface gaps between fills,
// 4px rounded data ends, 2px lines, hover tooltips on everything. The simple charts are plain HTML/CSS in _Body.cshtml.
(function () {
    'use strict';
    var charts = [];
    var reduced = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;

    function token(name, alpha) {
        var v = getComputedStyle(document.documentElement).getPropertyValue(name).trim().split(/\s+/).join(',');
        if (!v) return 'transparent';
        return alpha == null ? 'rgb(' + v + ')' : 'rgba(' + v + ',' + alpha + ')';
    }
    function fmt(n) { return Number(n || 0).toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }
    function short(n) { n = Number(n || 0); return Math.abs(n) >= 1000 ? (Math.round(n / 100) / 10) + 'k' : String(Math.round(n)); }

    function readData() {
        var el = document.getElementById('sl-chart-data');
        if (!el) return null;
        try { return JSON.parse(el.textContent); } catch (e) { return null; }
    }

    function destroy() { charts.forEach(function (c) { c.destroy(); }); charts = []; }

    function base(d) {
        return {
            maintainAspectRatio: false,
            animation: reduced ? false : { duration: 500 },
            plugins: {
                legend: { display: false },
                tooltip: {
                    rtl: d.rtl, textDirection: d.rtl ? 'rtl' : 'ltr',
                    backgroundColor: token('--rgb-qe-stack'), titleColor: token('--rgb-qe-stack-text'),
                    bodyColor: token('--rgb-qe-stack-text'), footerColor: token('--rgb-qe-stack-text'),
                    padding: 10, cornerRadius: 10, boxPadding: 4, usePointStyle: true
                }
            }
        };
    }
    function axes(d, opts) {
        var x = { reverse: d.rtl, grid: { display: false }, border: { display: false }, ticks: { color: token('--rgb-text-muted'), maxRotation: 0, autoSkip: true, maxTicksLimit: 12, font: { size: 10 } } };
        var y = { position: d.rtl ? 'right' : 'left', beginAtZero: true, border: { display: false }, grid: { color: token('--rgb-border') },
            ticks: { color: token('--rgb-text-faint'), maxTicksLimit: 5, font: { size: 10 }, callback: function (v) { return short(v); } } };
        return { x: Object.assign(x, (opts && opts.x) || {}), y: Object.assign(y, (opts && opts.y) || {}) };
    }

    function stacked(d) {
        var canvas = document.getElementById('sl-stack');
        if (!canvas) return;
        var last = d.stack.length - 1;
        var o = base(d);
        o.interaction = { mode: 'index', intersect: false };
        o.plugins.tooltip.callbacks = {
            title: function (items) { return items.length ? d.dayTitles[items[0].dataIndex] : ''; },
            label: function (item) { return ' ' + item.dataset.label + ': ' + fmt(item.raw); },
            footer: function (items) {
                var t = items.reduce(function (a, i) { return a + Number(i.raw || 0); }, 0);
                return d.text.total + ': ' + fmt(t);
            }
        };
        o.scales = axes(d, { x: { stacked: true }, y: { stacked: true } });
        charts.push(new Chart(canvas, {
            type: 'bar',
            data: {
                labels: d.days,
                datasets: d.stack.map(function (s, i) {
                    return {
                        label: s.label, data: s.data, backgroundColor: token(s.tone), hoverBackgroundColor: token(s.tone, 0.85),
                        borderColor: token('--rgb-surface'), borderWidth: { top: 2 }, borderSkipped: false,
                        borderRadius: i === last ? { topLeft: 4, topRight: 4 } : 0, maxBarThickness: 28, categoryPercentage: 0.8, barPercentage: 0.9
                    };
                })
            },
            options: o
        }));
    }

    function trend(d) {
        var canvas = document.getElementById('sl-trend');
        if (!canvas) return;
        var max = -1, maxAt = -1;
        d.trend.forEach(function (v, i) { if (Number(v) > max) { max = Number(v); maxAt = i; } });
        var o = base(d);
        o.interaction = { mode: 'index', intersect: false };
        o.plugins.tooltip.callbacks = {
            title: function (items) { return items.length ? d.dayTitles[items[0].dataIndex] || '' : ''; },
            label: function (item) { return ' ' + item.dataset.label + ': ' + fmt(item.raw); }
        };
        o.scales = axes(d);
        var ctx = canvas.getContext('2d');
        var fill = ctx.createLinearGradient(0, 0, 0, 260);
        fill.addColorStop(0, token('--rgb-navy-chart', 0.18));
        fill.addColorStop(1, token('--rgb-navy-chart', 0));
        charts.push(new Chart(canvas, {
            type: 'line',
            data: {
                labels: d.days,
                datasets: [
                    {
                        label: d.text.current, data: d.trend, borderColor: token('--rgb-navy-chart'), backgroundColor: fill, fill: true, borderWidth: 2,
                        tension: 0.3, pointRadius: d.trend.map(function (_, i) { return i === maxAt && max > 0 ? 5 : 0; }),
                        pointBackgroundColor: token('--rgb-surface'), pointBorderColor: token('--rgb-navy-chart'), pointBorderWidth: 2, pointHoverRadius: 5
                    },
                    {
                        label: d.text.previous, data: d.trendPrev.slice(0, d.days.length), borderColor: token('--rgb-text-faint'), borderDash: [5, 4],
                        borderWidth: 2, tension: 0.3, pointRadius: 0, pointHoverRadius: 4, fill: false
                    }
                ]
            },
            options: o
        }));
    }

    // floating bars: apps sales ↓ each commission ↓ net — labels drawn above the bars (selective direct labels)
    var valueLabels = {
        id: 'slValueLabels',
        afterDatasetsDraw: function (chart) {
            var meta = chart.getDatasetMeta(0);
            var ctx = chart.ctx;
            ctx.save();
            ctx.fillStyle = token('--rgb-text-heading');
            ctx.font = '700 11px ' + getComputedStyle(document.body).fontFamily;
            ctx.textAlign = 'center';
            meta.data.forEach(function (bar, i) {
                var label = chart.data.datasets[0].valueLabels[i];
                ctx.fillText(label, bar.x, Math.min(bar.y, bar.base) - 6);
            });
            ctx.restore();
        }
    };

    function waterfall(d) {
        var canvas = document.getElementById('sl-waterfall');
        if (!canvas || !d.waterfall.apps) return;
        var w = d.waterfall;
        var labels = [d.text.appsSales], data = [[0, Number(w.apps)]], colors = [token('--rgb-chan-apps')], valueLabelsArr = [short(w.apps)];
        var running = Number(w.apps);
        w.commissions.forEach(function (c) {
            labels.push(c.label);
            data.push([running - Number(c.value), running]);
            colors.push(token(c.tone));
            valueLabelsArr.push('− ' + short(c.value));
            running -= Number(c.value);
        });
        labels.push(d.text.net);
        data.push([0, Number(w.net)]);
        colors.push(token('--rgb-success'));
        valueLabelsArr.push(short(w.net));
        var o = base(d);
        o.layout = { padding: { top: 18 } };
        o.plugins.tooltip.callbacks = {
            label: function (item) { var r = item.raw; return ' ' + fmt(Math.abs(r[1] - r[0])); }
        };
        o.scales = axes(d, { x: { ticks: { color: token('--rgb-text-muted'), autoSkip: false, maxRotation: 0, font: { size: 10 } } } });
        charts.push(new Chart(canvas, {
            type: 'bar',
            data: { labels: labels, datasets: [{ data: data, backgroundColor: colors, borderRadius: 4, borderSkipped: false, maxBarThickness: 46, valueLabels: valueLabelsArr }] },
            options: o,
            plugins: [valueLabels]
        }));
    }

    function donut(d) {
        var canvas = document.getElementById('sl-donut');
        if (!canvas) return;
        var o = base(d);
        o.cutout = '68%';
        o.plugins.tooltip.callbacks = { label: function (item) { return ' ' + item.label + ': ' + fmt(item.raw); } };
        charts.push(new Chart(canvas, {
            type: 'doughnut',
            data: {
                labels: d.payments.map(function (p) { return p.label; }),
                datasets: [{ data: d.payments.map(function (p) { return p.value; }), backgroundColor: d.payments.map(function (p) { return token(p.tone); }),
                    borderColor: token('--rgb-surface'), borderWidth: 2, hoverOffset: 4 }]
            },
            options: o
        }));
    }

    function sparks(d) {
        document.querySelectorAll('canvas[data-sl-spark]').forEach(function (canvas) {
            var series = d[canvas.dataset.slSpark];
            if (!series || series.length < 2) return;
            charts.push(new Chart(canvas, {
                type: 'line',
                data: { labels: series.map(function (_, i) { return i; }), datasets: [{ data: series, borderColor: token('--rgb-navy-chart'), borderWidth: 1.5, pointRadius: 0, tension: 0.35, fill: false }] },
                options: {
                    maintainAspectRatio: false, animation: false, events: [],
                    plugins: { legend: { display: false }, tooltip: { enabled: false } },
                    scales: { x: { display: false, reverse: d.rtl }, y: { display: false } }
                }
            }));
        });
    }

    function draw() {
        destroy();
        if (typeof Chart === 'undefined') return;
        var d = readData();
        if (!d) return;
        Chart.defaults.font.family = getComputedStyle(document.body).fontFamily;
        stacked(d); trend(d); waterfall(d); donut(d); sparks(d);
    }

    document.addEventListener('sales:swapped', draw);
    document.addEventListener('raqib:themechange', draw);
    if (document.fonts && document.fonts.ready) document.fonts.ready.then(draw); else draw();
})();
