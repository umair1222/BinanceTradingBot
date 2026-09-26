// ─────────────────────────────────────────────────────────────
//  Binance Trading Bot — TradingView Lightweight Chart Bridge
// ─────────────────────────────────────────────────────────────

window.TradingChart = (function () {
    let chart = null;
    let candleSeries = null;
    let currentCandle = null;
    let candleIntervalSeconds = 900; // 15m default
    let markers = [];
    let entryLine = null;
    let tpLine = null;
    let slLine = null;

    function init(containerId) {
        const container = document.getElementById(containerId);
        if (!container) return;

        // Clean previous if any
        if (chart) {
            chart.remove();
            chart = null;
        }

        if (typeof LightweightCharts === 'undefined') {
            console.warn('LightweightCharts library not loaded yet.');
            return;
        }

        chart = LightweightCharts.createChart(container, {
            width: container.clientWidth,
            height: 380,
            layout: {
                background: { color: '#131720' },
                textColor: '#94a3b8'
            },
            grid: {
                vertLines: { color: '#1e2433' },
                horzLines: { color: '#1e2433' }
            },
            crosshair: {
                mode: LightweightCharts.CrosshairMode.Normal,
                vertLine: { color: '#6366f1', width: 1, style: 2 },
                horzLine: { color: '#6366f1', width: 1, style: 2 }
            },
            rightPriceScale: {
                borderColor: '#252b3a',
                autoScale: true
            },
            timeScale: {
                borderColor: '#252b3a',
                timeVisible: true,
                secondsVisible: false
            }
        });

        candleSeries = chart.addCandlestickSeries({
            upColor: '#22c55e',
            downColor: '#ef4444',
            borderUpColor: '#22c55e',
            borderDownColor: '#ef4444',
            wickUpColor: '#22c55e',
            wickDownColor: '#ef4444'
        });

        // Responsive resize
        const resizeObserver = new ResizeObserver(entries => {
            if (entries.length === 0 || !entries[0].contentRect) return;
            const { width } = entries[0].contentRect;
            if (chart && width > 0) {
                chart.applyOptions({ width });
            }
        });
        resizeObserver.observe(container);
    }

    function setCandles(candles) {
        if (!candleSeries || !candles || candles.length === 0) return;

        const formatted = [];
        const seen = new Set();

        for (const c of candles) {
            const timeSec = Math.floor(new Date(c.openTime).getTime() / 1000);
            if (seen.has(timeSec)) continue;
            seen.add(timeSec);

            formatted.push({
                time: timeSec,
                open: parseFloat(c.open),
                high: parseFloat(c.high),
                low: parseFloat(c.low),
                close: parseFloat(c.close)
            });
        }

        formatted.sort((a, b) => a.time - b.time);
        candleSeries.setData(formatted);

        if (formatted.length > 0) {
            currentCandle = Object.assign({}, formatted[formatted.length - 1]);
            chart.timeScale().fitContent();
        }
    }

    function updatePrice(price, timestampIso) {
        if (!candleSeries || !price) return;

        const p = parseFloat(price);
        const timeSec = timestampIso
            ? Math.floor(new Date(timestampIso).getTime() / 1000)
            : Math.floor(Date.now() / 1000);

        const currentPeriodSec = Math.floor(timeSec / candleIntervalSeconds) * candleIntervalSeconds;

        if (!currentCandle || currentCandle.time !== currentPeriodSec) {
            currentCandle = {
                time: currentPeriodSec,
                open: p,
                high: p,
                low: p,
                close: p
            };
        } else {
            currentCandle.close = p;
            if (p > currentCandle.high) currentCandle.high = p;
            if (p < currentCandle.low) currentCandle.low = p;
        }

        try {
            candleSeries.update(currentCandle);
        } catch (e) {
            // Ignore potential out-of-order tick
        }
    }

    function addMarker(side, price, pnl, timeIso) {
        if (!candleSeries) return;

        const timeSec = timeIso
            ? Math.floor(new Date(timeIso).getTime() / 1000)
            : Math.floor(Date.now() / 1000);

        const isBuy = side.toUpperCase() === 'BUY';
        const p = parseFloat(price).toFixed(2);

        let text = isBuy ? `BUY $${p}` : `SELL $${p}`;
        if (!isBuy && pnl !== undefined && pnl !== null) {
            const pnlVal = parseFloat(pnl);
            text += ` (${pnlVal >= 0 ? '+' : ''}$${pnlVal.toFixed(2)})`;
        }

        markers.push({
            time: timeSec,
            position: isBuy ? 'belowBar' : 'aboveBar',
            color: isBuy ? '#22c55e' : (pnl >= 0 ? '#22c55e' : '#ef4444'),
            shape: isBuy ? 'arrowUp' : 'arrowDown',
            text: text
        });

        // Keep last 30 markers sorted
        markers.sort((a, b) => a.time - b.time);
        if (markers.length > 30) markers.shift();

        candleSeries.setMarkers(markers);
    }

    function setPriceLines(entry, tp, sl) {
        clearPriceLines();
        if (!candleSeries) return;

        if (entry && parseFloat(entry) > 0) {
            entryLine = candleSeries.createPriceLine({
                price: parseFloat(entry),
                color: '#6366f1',
                lineWidth: 2,
                lineStyle: LightweightCharts.LineStyle.Dotted,
                axisLabelVisible: true,
                title: 'ENTRY'
            });
        }

        if (tp && parseFloat(tp) > 0) {
            tpLine = candleSeries.createPriceLine({
                price: parseFloat(tp),
                color: '#22c55e',
                lineWidth: 2,
                lineStyle: LightweightCharts.LineStyle.Dashed,
                axisLabelVisible: true,
                title: 'TAKE PROFIT'
            });
        }

        if (sl && parseFloat(sl) > 0) {
            slLine = candleSeries.createPriceLine({
                price: parseFloat(sl),
                color: '#ef4444',
                lineWidth: 2,
                lineStyle: LightweightCharts.LineStyle.Dashed,
                axisLabelVisible: true,
                title: 'STOP LOSS'
            });
        }
    }

    function clearPriceLines() {
        if (!candleSeries) return;
        if (entryLine) { candleSeries.removePriceLine(entryLine); entryLine = null; }
        if (tpLine) { candleSeries.removePriceLine(tpLine); tpLine = null; }
        if (slLine) { candleSeries.removePriceLine(slLine); slLine = null; }
    }

    return {
        init,
        setCandles,
        updatePrice,
        addMarker,
        setPriceLines,
        clearPriceLines
    };
})();
