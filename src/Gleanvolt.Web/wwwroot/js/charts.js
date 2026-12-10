// JS interop for the session-detail chart (issues #49 and #175), the forecast plan timeline (issue
// #50) and the energy day chart (issue #173). Thin on purpose: uPlot (vendored at lib/uplot/, see
// VENDORED.md) does the actual rendering; this only wires it to a DOM element id and keeps one
// instance per element so a Blazor Server circuit can dispose it cleanly on navigation.
window.solaxCharts = (function () {
    const charts = new Map();

    // Read once at render time rather than kept in sync with the OS theme: uPlot has no notion of a
    // live palette swap, and re-rendering on every prefers-color-scheme change is more machinery than
    // a chart that looks right until the next page load is worth.
    function cssVar(name, fallback) {
        const value = getComputedStyle(document.documentElement).getPropertyValue(name).trim();
        return value || fallback;
    }

    // The axes are drawn on canvas, so they don't inherit the page's face the way the HTML legend
    // does; uPlot's own default is a system sans, which sits badly under a serif page.
    function axisFont() {
        return "12px " + cssVar("--font-body", "serif");
    }

    // The viewer's language (#290), handed in by every render call as its last argument: the series'
    // names, the locale numbers are written in, and the month and day names the time axis uses.
    // Without it (an older caller) everything stays as it was: English names, the browser's locale.
    function label(text, key, fallback) {
        return (text && text.series && text.series[key]) || fallback;
    }

    function locale(text) {
        return (text && text.locale) || undefined;
    }

    // uPlot's own time axis, kept for its choice of ticks, with its US defaults ("11/4", "2pm")
    // replaced by the viewer's day-and-month order and the 24-hour clock every other time on these
    // pages uses. Rows: tick increment, then the template for a tick, and for the first tick of a new
    // year / month / day / hour / minute / second; the last column is uPlot's "mode".
    function localize(opts, text) {
        if (!text || !text.dateNames) {
            return opts;
        }

        const dm = text.dayMonth;
        opts.fmtDate = (tpl) => uPlot.fmtDate(tpl, text.dateNames);
        opts.series[0] = Object.assign({}, opts.series[0], { value: text.legendTime });
        opts.axes[0].values = [
            [3600 * 24 * 365, "{YYYY}", null, null, null, null, null, null, 1],
            [3600 * 24 * 28, "{MMM}", "\n{YYYY}", null, null, null, null, null, 1],
            [3600 * 24, dm, "\n{YYYY}", null, null, null, null, null, 1],
            [3600, "{HH}:{mm}", "\n" + dm + " {YYYY}", null, "\n" + dm, null, null, null, 1],
            [60, "{HH}:{mm}", "\n" + dm + " {YYYY}", null, "\n" + dm, null, null, null, 1],
            [1, "{HH}:{mm}:{ss}", "\n" + dm + " {YYYY}", null, "\n" + dm, null, null, null, 1],
        ];
        return opts;
    }

    // The forecast plan timeline (issue #50): forecast surplus against the charge window, with the
    // required-SOC-floor projection overlaid on a second axis -- one picture for what the entity list
    // on its own can't communicate. Recreated (not patched via setData) on every poll like the rest of
    // the plan page's live figures; a plan updates every few seconds, so a brief redraw is the honest
    // cost of staying current rather than a defect to work around.
    function renderTimelineChart(elementId, timestampsUnixSeconds, surplusWatts, floorPercent, windowStartSec, windowEndSec, nowSec, lowTariffWindows, text) {
        const el = document.getElementById(elementId);
        if (!el || typeof uPlot === "undefined") {
            return;
        }

        dispose(elementId);

        const accent = cssVar("--accent", "#b68235");
        const amber = cssVar("--amber", "#c98f1a");
        const ink = cssVar("--ink", "#201f1d");
        const line = cssVar("--line", "#dcd9d6");
        const gridFlow = cssVar("--grid-flow", "#7d7872");

        const opts = {
            width: el.clientWidth || 600,
            height: 280,
            scales: {
                x: { time: true },
                w: {},
                p: { range: [0, 100] },
            },
            cursor: { drag: { x: true, y: false } },
            series: [
                {},
                {
                    label: label(text, "forecastSurplus", "Forecast surplus"),
                    scale: "w",
                    stroke: accent,
                    width: 2,
                    fill: accent + "26",
                    value: (u, v) => (v == null ? "-" : Math.round(v).toLocaleString(locale(text)) + " W"),
                },
                {
                    label: label(text, "requiredFloor", "Required SOC floor"),
                    scale: "p",
                    stroke: amber,
                    width: 2,
                    dash: [4, 4],
                    value: (u, v) => (v == null ? "-" : Math.round(v) + "%"),
                },
            ],
            axes: [
                { stroke: ink, font: axisFont(), grid: { stroke: line } },
                // Explicit size: uPlot's auto-sizing left a 4-digit "6000 W" label clipped against the
                // canvas edge at the default gutter width.
                { scale: "w", stroke: ink, font: axisFont(), grid: { stroke: line }, size: 64, values: (u, vals) => vals.map((v) => v.toLocaleString(locale(text)) + " W") },
                { scale: "p", side: 1, stroke: ink, font: axisFont(), grid: { show: false }, size: 50, values: (u, vals) => vals.map((v) => v + "%") },
            ],
            hooks: {
                // A shaded band for the charge window, drawn behind the series -- the picture the
                // eleven separate numbers can't give: surplus, the floor, and the window all at once.
                draw: [
                    (u) => {
                        if (windowStartSec == null || windowEndSec == null) {
                            return;
                        }

                        const x0 = u.valToPos(windowStartSec, "x", true);
                        const x1 = u.valToPos(windowEndSec, "x", true);
                        const ctx = u.ctx;

                        ctx.save();
                        ctx.fillStyle = accent + "1a";
                        ctx.fillRect(x0, u.bbox.top, x1 - x0, u.bbox.height);
                        ctx.restore();
                    },
                    // Low tariff (#265): a strip along the bottom in the grid's colour, not a band, so it
                    // never blurs into the charge window above. [start, end] pairs in Unix seconds;
                    // optional, and only the overview passes them.
                    (u) => {
                        if (!lowTariffWindows || lowTariffWindows.length === 0) {
                            return;
                        }

                        const ctx = u.ctx;
                        const height = Math.round(6 * devicePixelRatio);
                        const left = u.bbox.left;
                        const right = u.bbox.left + u.bbox.width;

                        ctx.save();
                        ctx.fillStyle = gridFlow;

                        for (const [start, end] of lowTariffWindows) {
                            const x0 = Math.max(left, u.valToPos(start, "x", true));
                            const x1 = Math.min(right, u.valToPos(end, "x", true));

                            if (x1 > x0) {
                                ctx.fillRect(x0, u.bbox.top + u.bbox.height - height, x1 - x0, height);
                            }
                        }

                        ctx.restore();
                    },
                    // "Now" (#255, the overview's Today's plan card): a hairline in ink, so the window
                    // reads as ahead, under way or gone without working it out from the clock. Optional;
                    // the Forecasted tab passes none.
                    (u) => {
                        if (nowSec == null) {
                            return;
                        }

                        const x = Math.round(u.valToPos(nowSec, "x", true)) + 0.5;
                        const ctx = u.ctx;

                        ctx.save();
                        ctx.strokeStyle = ink;
                        ctx.lineWidth = 1;
                        ctx.setLineDash([2, 3]);
                        ctx.beginPath();
                        ctx.moveTo(x, u.bbox.top);
                        ctx.lineTo(x, u.bbox.top + u.bbox.height);
                        ctx.stroke();
                        ctx.restore();
                    },
                ],
            },
        };

        const chart = new uPlot(localize(opts, text), [timestampsUnixSeconds, surplusWatts, floorPercent], el);

        const resize = () => chart.setSize({ width: el.clientWidth || 600, height: 280 });
        window.addEventListener("resize", resize);

        charts.set(elementId, { chart, resize });
    }

    // The energy history as a day rather than as ninety-six rows (issue #173): what the roof made,
    // what crossed the meter each way, what the car took and where the battery sat, all against one
    // midnight-to-midnight axis. Modelled on the inverter portal's own day view, because that is the
    // picture the owner already reads -- with two things it cannot do: the forecast overlaid on the
    // solar it was a forecast of, and the stretches nobody observed left as holes.
    //
    // One payload object rather than a dozen positional arguments; the field names are what
    // EnergyChartSeries serialises to. All the arithmetic lives there, on purpose: this function
    // decides colours and shapes and nothing else.
    function renderEnergyDayChart(elementId, day, text) {
        const el = document.getElementById(elementId);
        if (!el || typeof uPlot === "undefined") {
            return;
        }

        dispose(elementId);

        const ink = cssVar("--ink", "#201f1d");
        const line = cssVar("--line", "#dcd9d6");
        const muted = cssVar("--muted", "#5f5b56");
        const solar = cssVar("--solar", "#d9a514");
        const gridColour = cssVar("--grid-flow", "#7d7872");
        const battery = cssVar("--battery", "#5f8a3a");
        const ev = cssVar("--ev", "#b4532a");
        const house = cssVar("--house", "#6d5a9e");

        // A bucket is a rectangle over a quarter hour, not a point in the middle of one. Stepped
        // paths draw what was recorded; a linear interpolation would draw slopes nothing did.
        const stepped = uPlot.paths.stepped({ align: 1 });
        const watts = (u, v) => (v == null ? "-" : Math.round(v).toLocaleString(locale(text)) + " W");

        // Points off on every series: ninety-six buckets a day, seven lines, and a marker on each one
        // is a chart made of dots. The cursor still reads every series into the legend.
        const power = (label, stroke, fill) => ({
            label,
            scale: "w",
            stroke,
            width: 2,
            fill: fill === false ? undefined : stroke + "26", // ~15% alpha
            paths: stepped,
            points: { show: false },
            value: watts,
        });

        const series = [{}, power(label(text, "solar", "Solar"), solar)];
        const data = [day.timestamps, day.solar];

        if (day.hasForecast) {
            // Dashed, and in the solar colour rather than a neutral one: it is a forecast *of that
            // line*, and two grey series (this and the meter) would be two grey series. Where the day
            // went as predicted the dashes disappear into the solar line, which is the right picture.
            series.push({
                label: label(text, "forecast", "Forecast"),
                scale: "w",
                stroke: solar,
                width: 1,
                dash: [4, 4],
                paths: stepped,
                points: { show: false },
                value: watts,
            });
            data.push(day.forecast);
        }

        series.push(
            power(label(text, "grid", "Grid"), gridColour, false),
            power(label(text, "battery", "Battery"), battery, false),
            power(label(text, "ev", "EV charger"), ev),
            power(label(text, "house", "House"), house, false),
            {
                label: label(text, "batterySoc", "Battery SOC"),
                scale: "p",
                stroke: battery,
                width: 1,
                dash: [2, 3],
                paths: stepped,
                points: { show: false },
                value: (u, v) => (v == null ? "-" : Math.round(v) + "%"),
            });
        data.push(day.grid, day.battery, day.ev, day.house, day.soc);

        const opts = {
            width: el.clientWidth || 600,
            height: 320,
            scales: {
                // The whole day, whatever part of it has rows -- a morning's data is a morning, not a
                // full-width chart that happens to stop at noon.
                x: { time: true, range: [day.dayStart, day.dayEnd] },
                w: {},
                p: { range: [0, 100] },
            },
            cursor: { drag: { x: true, y: false } },
            series,
            axes: [
                { stroke: ink, font: axisFont(), grid: { stroke: line } },
                // Wider than the plan chart's gutter: this axis goes below zero, and a "-4,000 W" label
                // that does not fit loses its minus sign against the canvas edge rather than wrapping.
                { scale: "w", stroke: ink, font: axisFont(), grid: { stroke: line }, size: 78, values: (u, vals) => vals.map((v) => v.toLocaleString(locale(text)) + " W") },
                { scale: "p", side: 1, stroke: ink, font: axisFont(), grid: { show: false }, size: 50, values: (u, vals) => vals.map((v) => v + "%") },
            ],
            hooks: {
                draw: [
                    (u) => {
                        const ctx = u.ctx;
                        ctx.save();

                        // The windows the service only partly saw. Marked rather than warned about,
                        // like the italic rows in the table: their figures are averages over what was
                        // observed, which is honest, but a reader must be able to see which ones.
                        ctx.fillStyle = muted + "88";
                        for (let i = 0; i < day.partialStarts.length; i++) {
                            const x0 = u.valToPos(day.partialStarts[i], "x", true);
                            const x1 = u.valToPos(day.partialEnds[i], "x", true);
                            ctx.fillRect(x0, u.bbox.top + u.bbox.height - 7, Math.max(x1 - x0, 2), 7);
                        }

                        // Zero matters here in a way it does not on the other charts: grid and battery
                        // are signed, and which side of this line they are on is the whole reading.
                        const y0 = u.valToPos(0, "w", true);
                        if (y0 >= u.bbox.top && y0 <= u.bbox.top + u.bbox.height) {
                            ctx.strokeStyle = ink;
                            ctx.globalAlpha = 0.35;
                            ctx.beginPath();
                            ctx.moveTo(u.bbox.left, y0);
                            ctx.lineTo(u.bbox.left + u.bbox.width, y0);
                            ctx.stroke();
                        }

                        ctx.restore();
                    },
                ],
            },
        };

        // The site's zone, not the browser's: the table underneath is in the site's local time, and a
        // chart an hour out of step with the rows below it is worse than no chart. Probed once rather
        // than trusted -- an id Intl has never heard of (a Windows zone name that had no IANA mapping)
        // would otherwise throw on the first tick label and leave the page with no chart at all, and
        // the browser's own zone is a far better answer than that.
        try {
            uPlot.tzDate(new Date(), day.timeZoneId);
            opts.tzDate = (ts) => uPlot.tzDate(new Date(ts * 1000), day.timeZoneId);
        } catch {
            // Left to uPlot's default, which is the browser's local time.
        }

        const chart = new uPlot(localize(opts, text), data, el);

        const resize = () => chart.setSize({ width: el.clientWidth || 600, height: 320 });
        window.addEventListener("resize", resize);

        charts.set(elementId, { chart, resize });
    }

    // The session as every meter saw it (issue #175), replacing the single SOC line #49 started with.
    // Same vocabulary as the day chart above -- signed grid and battery, watts left, per cent right,
    // the forecast dashed over the solar it was a forecast of -- over the session's own window, plus
    // the three things a session has and a calendar day does not: the car's own SOC, the stretches the
    // battery hold was armed for, and a rule at each moment something changed.
    //
    // One payload object, the field names being what SessionChartSeries serialises to. Straight lines,
    // not stepped: a sample is a reading at an instant, where an energy bucket is a rectangle over a
    // quarter hour. All the arithmetic is on the C# side; this decides colours and shapes only.
    function renderSessionChart(elementId, session, text) {
        const el = document.getElementById(elementId);
        if (!el || typeof uPlot === "undefined") {
            return;
        }

        dispose(elementId);

        const ink = cssVar("--ink", "#201f1d");
        const line = cssVar("--line", "#dcd9d6");
        const muted = cssVar("--muted", "#5f5b56");
        const solar = cssVar("--solar", "#d9a514");
        const gridColour = cssVar("--grid-flow", "#7d7872");
        const battery = cssVar("--battery", "#5f8a3a");
        const ev = cssVar("--ev", "#b4532a");
        const vehicle = cssVar("--vehicle", "#3b6ea5");
        const surplus = cssVar("--surplus", "#1f8a8f");
        const socFloor = cssVar("--soc-floor", "#a3447c");

        const watts = (u, v) => (v == null ? "-" : Math.round(v).toLocaleString(locale(text)) + " W");
        const percent = (u, v) => (v == null ? "-" : Math.round(v) + "%");

        // Points left to uPlot: a three-hour charge at a 30-second cadence is a chart made of dots if
        // they are forced on, and a session that lasted six samples is unreadable without them. The
        // default shows them exactly when there is room, which is the rule we would have written.
        const power = (label, stroke, fill) => ({
            label,
            scale: "w",
            stroke,
            width: 2,
            fill: fill === false ? undefined : stroke + "26", // ~15% alpha
            value: watts,
        });

        const series = [{}, power(label(text, "solar", "Solar"), solar)];
        const data = [session.timestamps, session.solar];

        if (session.hasForecast) {
            series.push({ label: label(text, "forecast", "Forecast"), scale: "w", stroke: solar, width: 1, dash: [4, 4], value: watts });
            data.push(session.forecast);
        }

        series.push(power(label(text, "grid", "Grid"), gridColour, false), power(label(text, "battery", "Battery"), battery, false), power(label(text, "ev", "EV charger"), ev));
        data.push(session.grid, session.battery, session.ev);

        // The surplus the controller decided on, and under it the part of the charge the pack was
        // lending (#223). Together they answer "why 6 A and not more" and "why anything at all": a loan
        // is the gap between a surplus too thin for the charger's floor and the floor, so it is drawn as
        // a filled band under the line it was bridging from rather than as a fifth power trace.
        if (session.hasSurplus) {
            series.push({ label: label(text, "surplus", "Surplus"), scale: "w", stroke: surplus, width: 1, dash: [6, 3], value: watts });
            data.push(session.surplus);
        }

        if (session.hasLoan) {
            series.push({ label: label(text, "batteryLoan", "Battery loan"), scale: "w", stroke: battery, width: 1, fill: battery + "33", value: watts });
            data.push(session.loan);
        }

        series.push({ label: label(text, "batterySoc", "Battery SOC"), scale: "p", stroke: battery, width: 1, dash: [2, 3], value: percent });
        data.push(session.soc);

        if (session.hasPlanFloor) {
            // The floor the SOC line above is judged against. Same scale, same colour family, drawn
            // thinner: a chart that shows SOC without it cannot distinguish "the pack was below the
            // floor" from "the pack was full and the car was refused anyway", which are the two
            // explanations a paused session on a sunny afternoon has.
            series.push({ label: label(text, "socFloor", "SOC floor"), scale: "p", stroke: socFloor, width: 1, dash: [5, 4], value: percent });
            data.push(session.socFloor);
        }

        if (session.hasVehicleSoc) {
            // Stepped, and stepped alone among these series: the car reports a reading taken at a time
            // of its own choosing and then says nothing for hours. A sloped line between two of those
            // would draw a charge curve the car never sent.
            series.push({
                label: label(text, "carSoc", "Car SOC"),
                scale: "p",
                stroke: vehicle,
                width: 2,
                paths: uPlot.paths.stepped({ align: 1 }),
                value: percent,
            });
            data.push(session.vehicleSoc);
        }

        const opts = {
            width: el.clientWidth || 600,
            height: 320,
            scales: {
                // The session's own window, whatever part of it has samples -- a charge the service
                // only saw the end of is the end of a charge, not a full-width chart.
                x: { time: true, range: [session.windowStart, session.windowEnd] },
                w: {},
                p: { range: [0, 100] },
            },
            cursor: { drag: { x: true, y: false } },
            series,
            axes: [
                { stroke: ink, font: axisFont(), grid: { stroke: line } },
                // Wide gutter, as on the day chart: this axis goes below zero, and a "-4,000 W" label
                // that does not fit loses its minus sign against the canvas edge rather than wrapping.
                { scale: "w", stroke: ink, font: axisFont(), grid: { stroke: line }, size: 78, values: (u, vals) => vals.map((v) => v.toLocaleString(locale(text)) + " W") },
                { scale: "p", side: 1, stroke: ink, font: axisFont(), grid: { show: false }, size: 50, values: (u, vals) => vals.map((v) => v + "%") },
            ],
            hooks: {
                // The stretches the discharge hold was armed for. drawClear, not draw: this one is a
                // full-height fill, and it belongs *behind* the series rather than tinting them --
                // the battery line inside a band is the evidence for whether the hold actually held,
                // which is the only way that question has ever been answerable.
                drawClear: [
                    (u) => {
                        const ctx = u.ctx;
                        ctx.save();
                        ctx.fillStyle = battery + "1a";
                        for (let i = 0; i < session.holdStarts.length; i++) {
                            const x0 = u.valToPos(session.holdStarts[i], "x", true);
                            const x1 = u.valToPos(session.holdEnds[i], "x", true);
                            ctx.fillRect(x0, u.bbox.top, Math.max(x1 - x0, 2), u.bbox.height);
                        }
                        ctx.restore();
                    },
                ],
                draw: [
                    (u) => {
                        const ctx = u.ctx;
                        ctx.save();

                        // A rule where something changed. The list under the chart says what; up here
                        // they only have to line up with the step in the line beside them.
                        ctx.strokeStyle = muted;
                        ctx.globalAlpha = 0.7;
                        ctx.setLineDash([3, 3]);
                        for (let i = 0; i < session.markTimes.length; i++) {
                            const x = Math.round(u.valToPos(session.markTimes[i], "x", true)) + 0.5;
                            ctx.beginPath();
                            ctx.moveTo(x, u.bbox.top);
                            ctx.lineTo(x, u.bbox.top + u.bbox.height);
                            ctx.stroke();
                        }
                        ctx.setLineDash([]);

                        // Zero matters here as it does on the day chart: grid and battery are signed,
                        // and which side of this line they are on is the whole reading.
                        const y0 = u.valToPos(0, "w", true);
                        if (y0 >= u.bbox.top && y0 <= u.bbox.top + u.bbox.height) {
                            ctx.strokeStyle = ink;
                            ctx.globalAlpha = 0.35;
                            ctx.beginPath();
                            ctx.moveTo(u.bbox.left, y0);
                            ctx.lineTo(u.bbox.left + u.bbox.width, y0);
                            ctx.stroke();
                        }

                        ctx.restore();
                    },
                ],
            },
        };

        // The site's zone, not the browser's, and probed before it is trusted -- see the day chart
        // above for why an id Intl has never heard of must not cost the page its chart.
        try {
            uPlot.tzDate(new Date(), session.timeZoneId);
            opts.tzDate = (ts) => uPlot.tzDate(new Date(ts * 1000), session.timeZoneId);
        } catch {
            // Left to uPlot's default, which is the browser's local time.
        }

        const chart = new uPlot(localize(opts, text), data, el);

        const resize = () => chart.setSize({ width: el.clientWidth || 600, height: 320 });
        window.addEventListener("resize", resize);

        charts.set(elementId, { chart, resize });
    }

    // Today and tomorrow of solar forecast (issue #219): the median as a line, the p10-p90 range as a
    // band behind it, a rule at the midnight between the two days and another at now.
    //
    // The band is the reason this chart exists rather than two more rows on the dashboard: on an
    // uncertain day the width of that gap is the whole story, and a single line hides it. It is drawn
    // by hand, like the session chart's hold bands, because a stepped envelope has to step exactly
    // where the lines do -- a period is a half-hour rectangle, not a point in the middle of one.
    //
    // One payload object, the field names being what ForecastChartSeries serialises to. All the
    // arithmetic is on the C# side; this decides colours and shapes only.
    function renderForecastChart(elementId, forecast, text) {
        const el = document.getElementById(elementId);
        if (!el || typeof uPlot === "undefined") {
            return;
        }

        dispose(elementId);

        const ink = cssVar("--ink", "#201f1d");
        const line = cssVar("--line", "#dcd9d6");
        const muted = cssVar("--muted", "#5f5b56");
        const solar = cssVar("--solar", "#d9a514");

        const stepped = uPlot.paths.stepped({ align: 1 });
        const watts = (u, v) => (v == null ? "-" : Math.round(v).toLocaleString(locale(text)) + " W");

        // The two edges are series of their own rather than only a shape: the cursor then reads all
        // three figures into the legend at once, which is the question the table below answers row by
        // row. Thin and faint, so the median stays the line the eye follows.
        const edge = (label) => ({
            label,
            scale: "w",
            stroke: solar + "99",
            width: 1,
            paths: stepped,
            points: { show: false },
            value: watts,
        });

        const opts = {
            width: el.clientWidth || 600,
            height: 320,
            scales: {
                // Both whole days, whatever part of them is held -- a forecast that only starts at
                // 10:44 is a morning missing, not a chart that begins at the left edge.
                x: { time: true, range: [forecast.windowStart, forecast.windowEnd] },
                // From zero up: the roof cannot make negative power, and an auto-ranged floor would
                // turn a night of zeroes into a baseline somewhere above the axis.
                w: { range: (u, min, max) => uPlot.rangeNum(0, max, 0.1, true) },
            },
            cursor: { drag: { x: true, y: false } },
            series: [
                {},
                {
                    label: label(text, "expected", "Expected"),
                    scale: "w",
                    stroke: solar,
                    width: 2,
                    paths: stepped,
                    points: { show: false },
                    value: watts,
                },
                edge(label(text, "low", "Low (p10)")),
                edge(label(text, "high", "High (p90)")),
            ],
            axes: [
                { stroke: ink, font: axisFont(), grid: { stroke: line } },
                { scale: "w", stroke: ink, font: axisFont(), grid: { stroke: line }, size: 70, values: (u, vals) => vals.map((v) => v.toLocaleString(locale(text)) + " W") },
            ],
            hooks: {
                // Behind the series, not over them: the median line has to stay readable inside its
                // own range. Same reasoning as the session chart's hold bands.
                drawClear: [
                    (u) => {
                        const ctx = u.ctx;
                        ctx.save();
                        ctx.fillStyle = solar + "33";

                        const xs = forecast.timestamps;
                        const lo = forecast.low;
                        const hi = forecast.high;
                        const X = (i) => u.valToPos(xs[i], "x", true);
                        const Y = (v) => u.valToPos(v, "w", true);

                        let s = 0;
                        while (s < xs.length) {
                            if (lo[s] == null || hi[s] == null) {
                                s++;
                                continue;
                            }

                            // One run of consecutive periods. A gap in the data is a gap in the band,
                            // for the same reason it is a gap in the line.
                            let e = s;
                            while (e + 1 < xs.length && lo[e + 1] != null && hi[e + 1] != null) {
                                e++;
                            }

                            if (e > s) {
                                // Stepped exactly as the lines are: a value holds from its own point
                                // to the next one, so every segment is a horizontal then a vertical.
                                ctx.beginPath();
                                ctx.moveTo(X(s), Y(hi[s]));
                                for (let j = s + 1; j <= e; j++) {
                                    ctx.lineTo(X(j), Y(hi[j - 1]));
                                    ctx.lineTo(X(j), Y(hi[j]));
                                }
                                ctx.lineTo(X(e), Y(lo[e]));
                                for (let j = e; j > s; j--) {
                                    ctx.lineTo(X(j), Y(lo[j - 1]));
                                    ctx.lineTo(X(j - 1), Y(lo[j - 1]));
                                }
                                ctx.closePath();
                                ctx.fill();
                            }

                            s = e + 1;
                        }

                        ctx.restore();
                    },
                ],
                draw: [
                    (u) => {
                        const ctx = u.ctx;
                        ctx.save();

                        // The midnight between the two days. Solid and full height: without it two
                        // days on one axis are one long smear with two humps in it.
                        const rule = (value, dashed) => {
                            const x = Math.round(u.valToPos(value, "x", true)) + 0.5;
                            if (x < u.bbox.left || x > u.bbox.left + u.bbox.width) {
                                return;
                            }

                            ctx.setLineDash(dashed ? [3, 3] : []);
                            ctx.beginPath();
                            ctx.moveTo(x, u.bbox.top);
                            ctx.lineTo(x, u.bbox.top + u.bbox.height);
                            ctx.stroke();
                            ctx.setLineDash([]);
                        };

                        ctx.strokeStyle = ink;
                        ctx.globalAlpha = 0.45;
                        rule(forecast.midnight, false);

                        // ...and now, so "the rest of today" needs no arithmetic. Dashed, because it
                        // is a moving thing and the midnight is not.
                        ctx.strokeStyle = muted;
                        ctx.globalAlpha = 0.9;
                        rule(forecast.now, true);

                        ctx.restore();
                    },
                ],
            },
        };

        // The site's zone, not the browser's, and probed before it is trusted -- see the day chart
        // above for why an id Intl has never heard of must not cost the page its chart.
        try {
            uPlot.tzDate(new Date(), forecast.timeZoneId);
            opts.tzDate = (ts) => uPlot.tzDate(new Date(ts * 1000), forecast.timeZoneId);
        } catch {
            // Left to uPlot's default, which is the browser's local time.
        }

        const chart = new uPlot(localize(opts, text), [forecast.timestamps, forecast.expected, forecast.low, forecast.high], el);

        const resize = () => chart.setSize({ width: el.clientWidth || 600, height: 320 });
        window.addEventListener("resize", resize);

        charts.set(elementId, { chart, resize });
    }

    // A price scale that always shows zero once any price is below it: a negative price means exporting
    // costs money, and which side of zero a step is on is the reading. Otherwise uPlot's own fit.
    function priceRange(values, extra) {
        return (u, min, max) => {
            const known = values.filter((v) => v != null).concat(extra == null ? [] : [extra]);
            if (known.length === 0) {
                return [0, 1];
            }
            let lo = Math.min(...known);
            let hi = Math.max(...known);
            if (lo < 0) {
                hi = Math.max(hi, 0);
            }
            const pad = (hi - lo) * 0.1 || Math.abs(hi) * 0.1 || 0.1;
            return [lo < 0 ? lo - pad : Math.max(0, lo - pad), hi + pad];
        };
    }

    // A horizontal rule at a value of a scale, when the value is in view.
    function rule(u, scale, value, stroke, dash) {
        const y = u.valToPos(value, scale, true);
        if (y < u.bbox.top || y > u.bbox.top + u.bbox.height) {
            return;
        }
        const ctx = u.ctx;
        ctx.save();
        ctx.strokeStyle = stroke;
        ctx.lineWidth = 1;
        if (dash) {
            ctx.setLineDash(dash.map((d) => d * devicePixelRatio));
        } else {
            ctx.globalAlpha = 0.35;
        }
        ctx.beginPath();
        ctx.moveTo(u.bbox.left, y);
        ctx.lineTo(u.bbox.left + u.bbox.width, y);
        ctx.stroke();
        ctx.restore();
    }

    // The site's zone for the time axis, probed once: see renderEnergyDayChart.
    function siteZone(opts, timeZoneId) {
        try {
            uPlot.tzDate(new Date(), timeZoneId);
            opts.tzDate = (ts) => uPlot.tzDate(new Date(ts * 1000), timeZoneId);
        } catch {
            // Left to uPlot's default, the browser's local time.
        }
    }

    function money(text, v, unit) {
        return v == null ? "-" : v.toLocaleString(locale(text), { minimumFractionDigits: 2, maximumFractionDigits: 2 }) + (unit ? " " + unit : "");
    }

    // The Energy page's second chart: what went to the grid each quarter hour (bars) and the export price it
    // was paid at (a stepped line on its own axis). One payload, ExportDayChartSeries; the earnings ride in
    // the legend only.
    function renderExportDayChart(elementId, day, text) {
        const el = document.getElementById(elementId);
        if (!el || typeof uPlot === "undefined") {
            return;
        }

        dispose(elementId);

        const ink = cssVar("--ink", "#201f1d");
        const line = cssVar("--line", "#dcd9d6");
        const gridColour = cssVar("--grid-flow", "#7d7872");
        const muted = cssVar("--muted", "#5f5b56");
        const currency = day.priceUnit.replace(/\/kWh$/, "");
        const kwh = (u, v) => (v == null ? "-" : v.toLocaleString(locale(text), { minimumFractionDigits: 3, maximumFractionDigits: 3 }) + " kWh");

        const series = [
            {},
            {
                label: label(text, "exported", "Exported"),
                scale: "kwh",
                stroke: gridColour,
                fill: gridColour + "66",
                width: 1,
                paths: uPlot.paths.bars({ align: 1, size: [0.9, Infinity] }),
                points: { show: false },
                value: kwh,
            },
            {
                label: label(text, "exportPrice", "Export price"),
                scale: "price",
                stroke: ink,
                width: 1.5,
                paths: uPlot.paths.stepped({ align: 1 }),
                points: { show: false },
                value: (u, v) => money(text, v, day.priceUnit),
            },
            {
                label: label(text, "importPrice", "Import price"),
                scale: "price",
                stroke: muted,
                width: 1.5,
                dash: [4, 3],
                paths: uPlot.paths.stepped({ align: 1 }),
                points: { show: false },
                value: (u, v) => money(text, v, day.priceUnit),
            },
            {
                // Not drawn: the legend reads it at the cursor, beside the bar and the price it is the product of.
                label: label(text, "earnings", "Earnings"),
                scale: "price",
                stroke: "transparent",
                paths: () => null,
                points: { show: false },
                value: (u, v) => money(text, v, currency),
            },
        ];

        // The spot prices, when the prices carry them: dotted, each in its final line's colour, after the earnings so
        // the data order below stays the same.
        const spotLines = [];
        const spot = (key, fallback, values, stroke) => {
            if (!values) {
                return;
            }
            series.push({
                label: label(text, key, fallback),
                scale: "price",
                stroke,
                width: 1,
                dash: [1, 3],
                paths: uPlot.paths.stepped({ align: 1 }),
                points: { show: false },
                value: (u, v) => money(text, v, day.priceUnit),
            });
            spotLines.push(values);
        };
        spot("exportSpot", "Export spot price", day.exportSpotPerKwh, ink);
        spot("importSpot", "Import spot price", day.importSpotPerKwh, muted);

        const opts = {
            width: el.clientWidth || 600,
            height: 240,
            scales: {
                x: { time: true, range: [day.dayStart, day.dayEnd] },
                kwh: { range: (u, min, max) => [0, Math.max(max || 0, 0.01) * 1.1] },
                price: { range: priceRange(day.pricePerKwh.concat(day.importPricePerKwh, ...spotLines)) },
            },
            cursor: { drag: { x: true, y: false } },
            series,
            axes: [
                { stroke: ink, font: axisFont(), grid: { stroke: line } },
                { scale: "kwh", stroke: ink, font: axisFont(), grid: { stroke: line }, size: 70, values: (u, vals) => vals.map((v) => v.toLocaleString(locale(text)) + " kWh") },
                {
                    scale: "price", side: 1, stroke: ink, font: axisFont(), grid: { show: false }, size: 70,
                    label: day.priceUnit, labelFont: axisFont(), labelSize: 20,
                    values: (u, vals) => vals.map((v) => money(text, v)),
                },
            ],
            hooks: {
                draw: [(u) => rule(u, "price", 0, ink)],
            },
        };

        siteZone(opts, day.timeZoneId);

        // uPlot sizes bars by the narrowest spacing between points that have a value, and counts null as a value:
        // the closing points a second apart would make every bar a hairline. Undefined is not counted.
        const bars = day.exportedKwh.map((v) => (v == null ? undefined : v));

        const chart = new uPlot(localize(opts, text), [day.timestamps, bars, day.pricePerKwh, day.importPricePerKwh, day.earnings, ...spotLines], el);

        const resize = () => chart.setSize({ width: el.clientWidth || 600, height: 240 });
        window.addEventListener("resize", resize);

        charts.set(elementId, { chart, resize });
    }

    // The Grid export page's price chart: today and tomorrow, stepped, with a rule at "now", a faint one where
    // tomorrow starts, and the owner's minimum dashed across both days while export control is on. One payload,
    // ExportPriceChartSeries.
    function renderExportPriceChart(elementId, prices, text) {
        const el = document.getElementById(elementId);
        if (!el || typeof uPlot === "undefined") {
            return;
        }

        dispose(elementId);

        const ink = cssVar("--ink", "#201f1d");
        const line = cssVar("--line", "#dcd9d6");
        const muted = cssVar("--muted", "#5f5b56");
        const accent = cssVar("--ev", "#b4532a");
        const minimum = prices.minimumPerKwh;
        const minimumDash = [6, 4];

        const series = [
            {},
            {
                label: label(text, "exportPrice", "Export price"),
                scale: "price",
                stroke: ink,
                width: 2,
                fill: ink + "14",
                paths: uPlot.paths.stepped({ align: 1 }),
                points: { show: false },
                value: (u, v) => money(text, v, prices.priceUnit),
            },
        ];
        const data = [prices.timestamps, prices.pricePerKwh];

        if (minimum != null) {
            // Drawn by the hook across the whole window; the series is here for its legend entry.
            series.push({
                label: label(text, "minimum", "Your minimum"),
                scale: "price",
                stroke: muted,
                dash: minimumDash,
                paths: () => null,
                points: { show: false },
                value: () => money(text, minimum, prices.priceUnit),
            });
            data.push(prices.timestamps.map(() => minimum));
        }

        const opts = {
            width: el.clientWidth || 600,
            height: 240,
            scales: {
                x: { time: true, range: [prices.dayStart, prices.dayEnd] },
                price: { range: priceRange(prices.pricePerKwh, minimum) },
            },
            cursor: { drag: { x: true, y: false } },
            series,
            axes: [
                { stroke: ink, font: axisFont(), grid: { stroke: line } },
                {
                    scale: "price", stroke: ink, font: axisFont(), grid: { stroke: line }, size: 70,
                    label: prices.priceUnit, labelFont: axisFont(), labelSize: 20,
                    values: (u, vals) => vals.map((v) => money(text, v)),
                },
            ],
            hooks: {
                draw: [
                    (u) => {
                        rule(u, "price", 0, ink);
                        if (minimum != null) {
                            rule(u, "price", minimum, muted, minimumDash);
                        }

                        const ctx = u.ctx;
                        const vertical = (ts, stroke, alpha) => {
                            const x = u.valToPos(ts, "x", true);
                            if (x < u.bbox.left || x > u.bbox.left + u.bbox.width) {
                                return;
                            }
                            ctx.save();
                            ctx.strokeStyle = stroke;
                            ctx.globalAlpha = alpha;
                            ctx.lineWidth = 1.5 * devicePixelRatio;
                            ctx.beginPath();
                            ctx.moveTo(x, u.bbox.top);
                            ctx.lineTo(x, u.bbox.top + u.bbox.height);
                            ctx.stroke();
                            ctx.restore();
                        };
                        vertical(prices.tomorrowStart, ink, 0.25);
                        vertical(prices.now, accent, 0.9);
                    },
                ],
            },
        };

        siteZone(opts, prices.timeZoneId);

        const chart = new uPlot(localize(opts, text), data, el);

        const resize = () => chart.setSize({ width: el.clientWidth || 600, height: 240 });
        window.addEventListener("resize", resize);

        charts.set(elementId, { chart, resize });
    }

    function dispose(elementId) {
        const entry = charts.get(elementId);
        if (!entry) {
            return;
        }

        window.removeEventListener("resize", entry.resize);
        entry.chart.destroy();
        charts.delete(elementId);
    }

    return { renderTimelineChart, renderEnergyDayChart, renderExportDayChart, renderExportPriceChart, renderSessionChart, renderForecastChart, dispose };
})();
