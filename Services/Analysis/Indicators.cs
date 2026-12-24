namespace InvertirOnlineApp.Services.Analysis
{
    /// <summary>
    /// Vela diaria (OHLCV). Las series siempre van ordenadas de la más vieja a la más nueva.
    /// </summary>
    public record Candle(DateTime Date, decimal Open, decimal High, decimal Low, decimal Close, decimal Volume);

    /// <summary>
    /// Indicadores técnicos puros (sin acceso a red). Usan las mismas fórmulas que TradingView:
    /// RSI, ATR y ADX con suavizado de Wilder; EMA sembrada con la SMA del primer período.
    /// Cada serie devuelta tiene el mismo largo que la entrada, con null donde todavía no hay datos.
    /// </summary>
    public static class Indicators
    {
        public static decimal?[] Sma(IReadOnlyList<decimal> v, int period)
        {
            var r = new decimal?[v.Count];
            decimal sum = 0;
            for (int i = 0; i < v.Count; i++)
            {
                sum += v[i];
                if (i >= period) sum -= v[i - period];
                if (i >= period - 1) r[i] = sum / period;
            }
            return r;
        }

        public static decimal?[] Ema(IReadOnlyList<decimal> v, int period)
        {
            var r = new decimal?[v.Count];
            if (v.Count < period) return r;
            decimal k = 2m / (period + 1);
            decimal ema = 0;
            for (int i = 0; i < period; i++) ema += v[i];
            ema /= period;
            r[period - 1] = ema;
            for (int i = period; i < v.Count; i++)
            {
                ema = (v[i] - ema) * k + ema;
                r[i] = ema;
            }
            return r;
        }

        /// <summary>EMA sobre una serie con huecos iniciales (null), p. ej. la línea MACD.</summary>
        private static decimal?[] EmaOfNullable(IReadOnlyList<decimal?> v, int period)
        {
            var r = new decimal?[v.Count];
            int start = 0;
            while (start < v.Count && v[start] == null) start++;
            var tail = v.Skip(start).Select(x => x ?? 0m).ToList();
            var e = Ema(tail, period);
            for (int i = 0; i < e.Length; i++) r[start + i] = e[i];
            return r;
        }

        /// <summary>RSI de Wilder (el estándar).</summary>
        public static decimal?[] Rsi(IReadOnlyList<decimal> c, int period = 14)
        {
            var r = new decimal?[c.Count];
            if (c.Count <= period) return r;
            decimal gain = 0, loss = 0;
            for (int i = 1; i <= period; i++)
            {
                var d = c[i] - c[i - 1];
                if (d > 0) gain += d; else loss -= d;
            }
            gain /= period; loss /= period;
            r[period] = ToRsi(gain, loss);
            for (int i = period + 1; i < c.Count; i++)
            {
                var d = c[i] - c[i - 1];
                gain = (gain * (period - 1) + Math.Max(d, 0)) / period;
                loss = (loss * (period - 1) + Math.Max(-d, 0)) / period;
                r[i] = ToRsi(gain, loss);
            }
            return r;
        }

        private static decimal ToRsi(decimal gain, decimal loss)
        {
            if (loss == 0) return gain == 0 ? 50 : 100;
            return 100 - 100 / (1 + gain / loss);
        }

        public record MacdResult(decimal?[] Macd, decimal?[] Signal, decimal?[] Histogram);

        public static MacdResult Macd(IReadOnlyList<decimal> c, int fast = 12, int slow = 26, int signal = 9)
        {
            var ef = Ema(c, fast);
            var es = Ema(c, slow);
            var macd = new decimal?[c.Count];
            for (int i = 0; i < c.Count; i++)
                if (ef[i].HasValue && es[i].HasValue) macd[i] = ef[i] - es[i];
            var sig = EmaOfNullable(macd, signal);
            var hist = new decimal?[c.Count];
            for (int i = 0; i < c.Count; i++)
                if (macd[i].HasValue && sig[i].HasValue) hist[i] = macd[i] - sig[i];
            return new MacdResult(macd, sig, hist);
        }

        private static decimal TrueRange(IReadOnlyList<Candle> x, int i) =>
            i == 0
                ? x[0].High - x[0].Low
                : Math.Max(x[i].High - x[i].Low,
                    Math.Max(Math.Abs(x[i].High - x[i - 1].Close), Math.Abs(x[i].Low - x[i - 1].Close)));

        /// <summary>ATR de Wilder.</summary>
        public static decimal?[] Atr(IReadOnlyList<Candle> x, int period = 14)
        {
            var r = new decimal?[x.Count];
            if (x.Count <= period) return r;
            decimal atr = 0;
            for (int i = 1; i <= period; i++) atr += TrueRange(x, i);
            atr /= period;
            r[period] = atr;
            for (int i = period + 1; i < x.Count; i++)
            {
                atr = (atr * (period - 1) + TrueRange(x, i)) / period;
                r[i] = atr;
            }
            return r;
        }

        public record AdxResult(decimal?[] Adx, decimal?[] PlusDi, decimal?[] MinusDi);

        /// <summary>ADX de Wilder: fuerza de la tendencia (no su dirección). &gt;25 = tendencia fuerte.</summary>
        public static AdxResult Adx(IReadOnlyList<Candle> x, int period = 14)
        {
            int n = x.Count;
            var adx = new decimal?[n];
            var pdi = new decimal?[n];
            var mdi = new decimal?[n];
            if (n <= period * 2) return new AdxResult(adx, pdi, mdi);

            decimal trS = 0, pS = 0, mS = 0;
            var dx = new decimal?[n];
            for (int i = 1; i < n; i++)
            {
                var up = x[i].High - x[i - 1].High;
                var down = x[i - 1].Low - x[i].Low;
                var pdm = up > down && up > 0 ? up : 0;
                var mdm = down > up && down > 0 ? down : 0;
                var tr = TrueRange(x, i);
                if (i <= period)
                {
                    trS += tr; pS += pdm; mS += mdm;
                    if (i < period) continue;
                }
                else
                {
                    trS = trS - trS / period + tr;
                    pS = pS - pS / period + pdm;
                    mS = mS - mS / period + mdm;
                }
                if (trS == 0) continue;
                var p = 100 * pS / trS;
                var m = 100 * mS / trS;
                pdi[i] = p; mdi[i] = m;
                dx[i] = p + m == 0 ? 0 : 100 * Math.Abs(p - m) / (p + m);
            }

            int first = period * 2 - 1;
            decimal sum = 0;
            for (int i = period; i <= first; i++) sum += dx[i] ?? 0;
            decimal a = sum / period;
            adx[first] = a;
            for (int i = first + 1; i < n; i++)
            {
                a = (a * (period - 1) + (dx[i] ?? 0)) / period;
                adx[i] = a;
            }
            return new AdxResult(adx, pdi, mdi);
        }

        public record BollingerResult(decimal?[] Middle, decimal?[] Upper, decimal?[] Lower);

        public static BollingerResult Bollinger(IReadOnlyList<decimal> c, int period = 20, decimal k = 2)
        {
            var mid = Sma(c, period);
            var up = new decimal?[c.Count];
            var lo = new decimal?[c.Count];
            for (int i = period - 1; i < c.Count; i++)
            {
                var m = mid[i]!.Value;
                decimal ss = 0;
                for (int j = i - period + 1; j <= i; j++) ss += (c[j] - m) * (c[j] - m);
                var sd = (decimal)Math.Sqrt((double)(ss / period));
                up[i] = m + k * sd;
                lo[i] = m - k * sd;
            }
            return new BollingerResult(mid, up, lo);
        }

        /// <summary>Volatilidad anualizada (desvío estándar de los retornos logarítmicos diarios), en %.</summary>
        public static decimal? AnnualizedVolatility(IReadOnlyList<decimal> c, int days = 60)
        {
            if (c.Count < days + 1) days = c.Count - 1;
            if (days < 10) return null;
            var rets = new List<double>();
            for (int i = c.Count - days; i < c.Count; i++)
                if (c[i - 1] > 0 && c[i] > 0) rets.Add(Math.Log((double)(c[i] / c[i - 1])));
            if (rets.Count < 10) return null;
            var avg = rets.Average();
            var sd = Math.Sqrt(rets.Sum(r => (r - avg) * (r - avg)) / (rets.Count - 1));
            return (decimal)(sd * Math.Sqrt(252) * 100);
        }

        /// <summary>Peor caída desde un máximo dentro de la ventana, en % (número negativo).</summary>
        public static decimal? MaxDrawdown(IReadOnlyList<decimal> c, int days = 252)
        {
            if (c.Count < 2) return null;
            int start = Math.Max(0, c.Count - days);
            decimal peak = c[start], worst = 0;
            for (int i = start; i < c.Count; i++)
            {
                if (c[i] > peak) peak = c[i];
                if (peak > 0) worst = Math.Min(worst, (c[i] - peak) / peak);
            }
            return worst * 100;
        }

        /// <summary>Retorno en % de las últimas N ruedas.</summary>
        public static decimal? Return(IReadOnlyList<decimal> c, int days)
        {
            if (c.Count <= days || c[c.Count - 1 - days] == 0) return null;
            return (c[^1] / c[c.Count - 1 - days] - 1) * 100;
        }

        /// <summary>
        /// Soportes y resistencias: mínimos y máximos locales (pivotes de "w" velas a cada lado)
        /// agrupados cuando están a menos de "mergePct" % entre sí. Devuelve los más cercanos al precio.
        /// </summary>
        public static (List<decimal> Supports, List<decimal> Resistances) Levels(
            IReadOnlyList<Candle> x, int lookback = 180, int w = 5, decimal mergePct = 1.5m)
        {
            int start = Math.Max(w, x.Count - lookback);
            var lows = new List<decimal>();
            var highs = new List<decimal>();
            for (int i = start; i < x.Count - w; i++)
            {
                bool isLow = true, isHigh = true;
                for (int j = i - w; j <= i + w; j++)
                {
                    if (j == i) continue;
                    if (x[j].Low < x[i].Low) isLow = false;
                    if (x[j].High > x[i].High) isHigh = false;
                }
                if (isLow) lows.Add(x[i].Low);
                if (isHigh) highs.Add(x[i].High);
            }
            var price = x[^1].Close;
            var sup = Merge(lows, mergePct).Where(l => l < price).OrderByDescending(l => l).Take(3).ToList();
            var res = Merge(highs, mergePct).Where(h => h > price).OrderBy(h => h).Take(3).ToList();
            return (sup, res);
        }

        private static List<decimal> Merge(List<decimal> levels, decimal pct)
        {
            var sorted = levels.OrderBy(l => l).ToList();
            var groups = new List<List<decimal>>();
            foreach (var l in sorted)
            {
                if (groups.Count > 0 && (l - groups[^1].Average()) / groups[^1].Average() * 100 <= pct)
                    groups[^1].Add(l);
                else
                    groups.Add(new List<decimal> { l });
            }
            return groups.Select(g => g.Average()).ToList();
        }

        public static decimal? Last(this decimal?[] s) => s.Length == 0 ? null : s[^1];

        /// <summary>Valor N ruedas atrás.</summary>
        public static decimal? Ago(this decimal?[] s, int n) => s.Length > n ? s[s.Length - 1 - n] : null;
    }
}
