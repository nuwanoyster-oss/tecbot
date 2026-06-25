using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using TechBot.MODELS;
using Telegram.Bot.Types;

namespace TechBot.ENGINE
{
    public static class SignalEngine_V120_Test
    {

     
        private static readonly object _lock = new();

        // ================= RANGE STATE =================
        private static readonly ConcurrentDictionary<string, decimal>
            RangeHigh = new();

        private static readonly ConcurrentDictionary<string, decimal>
            RangeLow = new();

        private static readonly ConcurrentDictionary<string, DateTime>
            RangeTime = new();


        public enum MarketState
        {
            StrongTrend,

            Trend,

            Pullback,

            Range,

            Exhausted
        }


        // ================= ATR =================
        private static decimal ATR(IndicatorSnapshot i)
        {
            if (i == null)
                return 0.0001m;

            return i.ATR > 0
                ? i.ATR
                : 0.0001m;
        }




        #region "EMA"

            private static TradeDirection EMA(IndicatorSnapshot i)
            {
                if (i == null)
                    return TradeDirection.None;

                decimal gapPct =
                    Math.Abs(i.EMA20 - i.EMA55) /
                    (i.EMA55 + 0.00000001m);

                if (gapPct < 0.0005m)
                    return TradeDirection.None;

                if (i.EMA9 > i.EMA20 &&
                    i.EMA20 > i.EMA55)
                {
                    return TradeDirection.Long;
                }

                if (i.EMA9 < i.EMA20 &&
                    i.EMA20 < i.EMA55)
                {
                    return TradeDirection.Short;
                }

                return TradeDirection.None;
            }

            // ================= EMA SLOPE =================
            private static bool EMASlopeAligned(IndicatorSnapshot i, TradeDirection d)
            {
                if (i == null)
                    return false;

                decimal ema9Slope =
                    i.EMA9 - i.PrevEMA9;

                decimal ema20Slope =
                    i.EMA20 - i.PrevEMA20;

                decimal minSlope =
                    i.ATR * 0.02m;

                if (d == TradeDirection.Long)
                {
                    return
                        ema9Slope > minSlope && ema20Slope > 0;
                }

                return
                   ema9Slope < -minSlope && ema20Slope < 0;

            }

            private static decimal EMASpread(IndicatorSnapshot i)
            {
                return Math.Abs(i.EMA20 - i.EMA55);
            }

            private static bool StrongEMA(IndicatorSnapshot i)
            {
                decimal spread =
                    EMASpread(i);

                return spread >
                       ATR(i) * 0.25m;
            }

        #endregion


        private static decimal TrendQuality(List<Candle> c,TradeDirection d)
        {
            decimal score = 0;

            int good =
                c.TakeLast(8)
                 .Count(x =>
                    d == TradeDirection.Long
                    ? x.Close > x.Open
                    : x.Close < x.Open);

            score += good;

            return score;
        }

        // ================= STRUCTURE =================
        private static TradeDirection Structure(List<Candle> c)
        {
            if (c == null || c.Count < 15)
                return TradeDirection.None;

            decimal recentHigh =
                c.Skip(c.Count - 5)
                 .Take(5)
                 .Max(x => x.High);

            decimal midHigh =
                c.Skip(c.Count - 10)
                 .Take(5)
                 .Max(x => x.High);

            decimal oldHigh =
                c.Skip(c.Count - 15)
                 .Take(5)
                 .Max(x => x.High);

            decimal recentLow =
                c.Skip(c.Count - 5)
                 .Take(5)
                 .Min(x => x.Low);

            decimal midLow =
                c.Skip(c.Count - 10)
                 .Take(5)
                 .Min(x => x.Low);

            decimal oldLow =
                c.Skip(c.Count - 15)
                 .Take(5)
                 .Min(x => x.Low);

            bool bullish =
      recentHigh > oldHigh &&
      recentLow > midLow;

            bool bearish =
                recentHigh < oldHigh &&
                recentLow < midLow;

            if (bullish)
                return TradeDirection.Long;

            if (bearish)
                return TradeDirection.Short;

            return TradeDirection.None;
        }


        #region "VOLUME"

        private static decimal VolumePressure(List<Candle> c)
            {
                decimal buy = 0;
                decimal sell = 0;

                foreach (var x in c.TakeLast(8))
                {
                    decimal body =
                        Math.Abs(x.Close - x.Open);

                    decimal power =
                        body * x.Volume;

                    if (x.Close > x.Open)
                        buy += power;
                    else
                        sell += power;
                }

                decimal total =
                    buy + sell;

                if (total <= 0)
                    return 0;

                return (buy - sell) / total;
            }
            private static bool VolumeExpansion(List<Candle> c, TradeDirection d)
            {
                if (c.Count < 25)
                    return false;

                decimal avgVol =
                    c.Skip(c.Count - 22)
                     .Take(20)
                     .Average(x => x.Volume);

                var last = c[^2];

                bool volumeSpike =
                     last.Volume > avgVol * 1.25m;

                bool directionalBody =
                    d == TradeDirection.Long
                    ? last.Close > last.Open
                    : last.Close < last.Open;

                return volumeSpike &&
                       directionalBody;
            }
            private static decimal VolumePersistenceQuality(List<Candle> c)
            {
                if (c.Count < 15)
                    return 0;

                decimal avgRecent =
                    c.TakeLast(5)
                     .Average(x => x.Volume);

                decimal avgOld =
                    c.Skip(c.Count - 15)
                     .Take(10)
                     .Average(x => x.Volume);

                if (avgRecent > avgOld * 1.15m)
                {
                    return 4;
                }

                return 0;
            }
            private static bool VolumeHealthy(List<Candle> c)
            {
                decimal avg5 =
                    c.TakeLast(5)
                     .Average(x => x.Volume);

                decimal avg20 =
                    c.TakeLast(20)
                     .Average(x => x.Volume);

                return avg5 >
                       avg20 * 0.90m;
            }

        #endregion


        #region "MOMENTUM"

        private static decimal Momentum(List<Candle> c, decimal atr)
        {
            if (c == null ||
                c.Count < 8 ||
                atr <= 0)
            {
                return 0;
            }

            decimal move =
                    c[^2].Close -
                    c[^8].Close;

            return move / atr;
        }

        private static decimal MomentumQuality(List<Candle> c, TradeDirection d, decimal atr)
        {
            decimal score = 0;

            decimal move =
            Math.Abs(c[^2].Close - c[^5].Close);

            decimal stretch =
            move / (atr + 0.0001m);

            if (stretch > 1.5m &&
               stretch < 3.5m)
            {
                score += 3;
            }

            return score;
        }

        #endregion


        // ================= COMPRESSION =================
        private static decimal Compression(List<Candle> c)
        {
            var last =
                c.TakeLast(10);

            decimal body =
                last.Average(x =>
                    Math.Abs(
                        x.Close - x.Open));

            decimal total =
                last.Average(x =>
                    x.High - x.Low);

            return body /
                   (total + 0.0001m);
        }


        #region "RECENT SWINGS"

        private static decimal RecentSwingLow(List<Candle> c)
        {
            return c.TakeLast(25)
                .Min(x => x.Low);
        }

        private static decimal RecentSwingHigh(List<Candle> c)
        {
            return c.TakeLast(25)
                .Max(x => x.High);
        }

        #endregion




        private static decimal ExitZonePressure(List<Candle> c, decimal high, decimal low)
        {
            var last = c[^2];

            decimal range =
                high - low;

            decimal distTop =
                high - last.Close;

            decimal distBot =
                last.Close - low;

            decimal pressure = 0;

            if (distTop < range * 0.05m)
                pressure += 25;

            if (distBot < range * 0.05m)
                pressure += 25;

            decimal avgVol =
                c.TakeLast(15)
                 .Average(x => x.Volume);

            if (last.Volume >
                avgVol * 1.8m)
            {
                pressure += 25;
            }

            return Math.Clamp(
                pressure,
                0,
                100);

        }

        private static bool IsExitZone(List<Candle> c, decimal high, decimal low)
        {
            return ExitZonePressure(
                c,
                high,
                low) > 72;
        }

        // ================= LATE FILTER =================
        private static bool IsLateExpansion(List<Candle> c, decimal atr)
        {
            if (c.Count < 7)
                return false;

            decimal stretch =
                Math.Abs(
                    c[^2].Close -
                    c[^6].Close)
                / (atr + 0.0001m);

            return stretch > 3.5m;
        }

        // ================= CHOP FILTER =================
        private static bool IsChoppy(List<Candle> c)
        {
            return Compression(c) < 0.10m;
        }



        private static MarketState DetectMarketState(
     List<Candle> c,
     TradeDirection d,
     decimal atr)
        {
            if (c == null || c.Count < 20)
                return MarketState.Range;

            if (ExhaustedMove(c, atr, d))
                return MarketState.Exhausted;

            if (StrongTrend(c, d, atr))
                return MarketState.StrongTrend;

            decimal stretch =
                Math.Abs(c[^2].Close - c[^8].Close) /
                (atr + 0.0001m);

            if (Compression(c) < 0.12m)
                return MarketState.Range;

            if (stretch > 1.8m)
                return MarketState.Trend;

            return MarketState.Pullback;
        }


        // ================= TREND STRENGTH =================
        private static bool StrongTrend(List<Candle> c, TradeDirection d, decimal atr)
        {
            if (c.Count < 8)
                return false;

            var last6 =
                c.TakeLast(6).ToList();

            int good = 0;
            decimal bodySum = 0;

            foreach (var x in last6)
            {
                decimal body =
                    Math.Abs(x.Close - x.Open);

                bodySum += body;

                if (d == TradeDirection.Long &&
                    x.Close > x.Open)
                    good++;

                if (d == TradeDirection.Short &&
                    x.Close < x.Open)
                    good++;
            }

            decimal move =
                Math.Abs(
                    c[^2].Close -
                    c[^7].Close);

            return
            good >= 3 &&
            move > atr * 0.5m &&
            bodySum > atr * 1.0m;
        }

        // ================= EXHAUSTED MOVE =================
        private static bool ExhaustedMove(List<Candle> c, decimal atr, TradeDirection d)
        {
            if (c.Count < 10)
                return false;

            decimal move =
                Math.Abs(
                    c[^2].Close -
                    c[^8].Close);

            decimal stretch =
                move / (atr + 0.0001m);

            return stretch > 6.0m;
        }

        // ================= FAKE BREAKOUT =================
        private static bool FakeBreakout(List<Candle> c, TradeDirection d)
        {
            if (c.Count < 4)
                return false;

            var last = c[^2];

            decimal body =
                Math.Max(
                    Math.Abs(
                        last.Close - last.Open),
                    0.0001m);

            decimal wickTop =
                last.High -
                Math.Max(
                    last.Close,
                    last.Open);

            decimal wickBot =
                Math.Min(
                    last.Close,
                    last.Open) -
                last.Low;

            if (d == TradeDirection.Long)
            {
                return wickTop >
                       body * 2.2m;
            }

            return wickBot >
                   body * 2.2m;
        }

        // ================= EXTREME DUMP FILTER =================
        private static bool IsExtremeDump(List<Candle> c, TradeDirection d, decimal atr)
        {
            if (c.Count < 10)
                return false;

            decimal move =
                Math.Abs(
                    c[^2].Close -
                    c[^8].Close);

            decimal stretch = move / (atr + 0.0001m);

            if (stretch > 6.0m)
            {
                // SHORT AFTER BIG DUMP
                if (d == TradeDirection.Short &&
                    c[^2].Close < c[^2].Open)
                {
                    return true;
                }

                // LONG AFTER BIG PUMP
                if (d == TradeDirection.Long &&
                    c[^2].Close > c[^2].Open)
                {
                    return true;
                }
            }

            return false;
        }

        // ================= AGED MOVE FILTER =================
        private static bool IsAgedMove(List<Candle> c, TradeDirection d)
        {
            if (c == null || c.Count < 8)
                return false;

            int sameDir = 0;

            foreach (var x in c.TakeLast(8))
            {
                if (d == TradeDirection.Long &&
                    x.Close > x.Open)
                    sameDir++;

                if (d == TradeDirection.Short &&
                    x.Close < x.Open)
                    sameDir++;
            }

            return sameDir >= 7;
        }

        // ================= ENTRY SCORE =================
        private static decimal EntryScore(List<Candle> c, TradeDirection d, decimal atr)
        {
            decimal score = 50;

            var last = c[^2];

            if (d == TradeDirection.Long &&
                last.Close > last.Open)
            {
                score += 15;
            }

            if (d == TradeDirection.Short &&
                last.Close < last.Open)
            {
                score += 15;
            }

            if (VolumePressure(c) > 0 &&
                d == TradeDirection.Long)
            {
                score += 10;
            }

            if (VolumePressure(c) < 0 &&
                d == TradeDirection.Short)
            {
                score += 10;
            }

            if (StrongTrend(c, d, atr))
            {
                score += 12;
            }

            return Math.Clamp(
                score,
                0,
                100);
        }






        // ================= FUSION SCORE =================
        private static decimal FusionScore(List<Candle> c, IndicatorSnapshot i, TradeDirection d, decimal high, decimal low, decimal atr)
        {
            decimal score = 10;

            // EMA
            if (EMA(i) == d)
                score += 15;

            if (StrongEMA(i))
                score += 3;

            // STRUCTURE
            var structureDir = Structure(c);

            if (structureDir == d)
                score += 10;
            else if (structureDir != TradeDirection.None)
                score -= 8;

            // TREND
            if (StrongTrend(c, d, atr))
                score += 4;

            // MOMENTUM
            decimal momentum = Momentum(c, atr);

            if (d == TradeDirection.Long && momentum > 1.2m && momentum < 4.5m)
            {
                score += 3;
            }

            if (d == TradeDirection.Short &&
                momentum < -1.2m &&
                momentum > -4.5m)
            {
                score += 3;
            }

            // VOLUME
            if (VolumeExpansion(c, d))
                score += 3;

            // BODY POWER
            var last = c[^2];

            decimal body = Math.Abs(last.Close - last.Open);

            if (body > atr * 0.70m &&
                 body < atr * 2.20m)
            {
                score += 3;
            }

            // COMPRESSION
            if (Compression(c) > 0.20m)
                score += 3;

            // EXIT PRESSURE
            score -=
                ExitZonePressure(
                    c,
                    high,
                    low) * 0.25m;

            score += TrendQuality(c, d) * 0.50m;
            score += MomentumQuality(c, d, atr);
            score += TrendStabilityQuality(c, d);
            score += PullbackQuality(c, d, atr);
            score += VolumePersistenceQuality(c);


            decimal power = PowerScore(c, d, atr);
            score += Math.Min(power, 5);

            if (!VolumeExpansion(c, d))
                score -= 2;

            if (!VolumeHealthy(c))
                score -= 2;

            if (!StrongTrend(c, d, atr))
                score -= 3;

            if (Math.Abs(Momentum(c, atr)) < 1.5m)
                score -= 3;

            return Math.Clamp(
                score,
                0,
                100);
        }





        // =======================================================
        // RECENT PUMP / DUMP DETECTOR
        // =======================================================
        private static bool RecentPumpFilter(List<Candle> candles, TradeDirection direction, decimal atr)
        {
            if (candles == null || candles.Count < 20)
                return false;

            decimal move =
                Math.Abs(
                    candles[^2].Close -
                    candles[^12].Close);

            decimal stretch =
                move / Math.Max(atr, 0.0000001m);

            if (stretch < 8.5m)
                return false;

            int sameDirectionCandles = 0;

            foreach (var c in candles.Skip(Math.Max(0, candles.Count - 12)))
            {
                if (direction == TradeDirection.Long &&
                    c.Close > c.Open)
                    sameDirectionCandles++;

                if (direction == TradeDirection.Short &&
                    c.Close < c.Open)
                    sameDirectionCandles++;
            }

            return sameDirectionCandles >= 11;
        }

        private static decimal TrendStabilityQuality(List<Candle> c, TradeDirection d)
        {
            decimal score = 0;

            int good = 0;

            foreach (var x in c.TakeLast(8))
            {
                if (d == TradeDirection.Long &&
                    x.Close > x.Open)
                    good++;

                if (d == TradeDirection.Short &&
                    x.Close < x.Open)
                    good++;
            }

            if (good >= 5)
                score += 4;

            if (good >= 6)
                score += 2;

            return score;
        }

        private static decimal PullbackQuality(List<Candle> c, TradeDirection d, decimal atr)
        {
            if (c.Count < 8)
                return 0;

            decimal score = 0;

            decimal move =
                Math.Abs(
                    c[^2].Close -
                    c[^6].Close);

            decimal stretch =
                move / (atr + 0.0001m);

            if (stretch > 1.5m && stretch < 2.8m)
            {
                score += 3;
            }

            return score;
        }

        private static decimal PowerScore(List<Candle> c, TradeDirection d, decimal atr)
        {
            decimal score = 0;

            var last8 = c.TakeLast(8).ToList();

            decimal move =
                Math.Abs(
                    last8.Last().Close -
                    last8.First().Close);

            decimal stretch =
                move / (atr + 0.0001m);

            if (stretch > 1.5m &&
    stretch < 3m)
            {
                score += 3;
            }

            if (stretch >= 3m)
            {
                score -= 2;
            }

            int sameDir = 0;

            foreach (var x in last8)
            {
                if (d == TradeDirection.Long &&
                    x.Close > x.Open)
                    sameDir++;

                if (d == TradeDirection.Short &&
                    x.Close < x.Open)
                    sameDir++;
            }

            if (sameDir >= 5)
                score += 5;

            decimal vp =
                VolumePressure(c);

            if (d == TradeDirection.Long &&
    vp > 0.35m)
                score += 2;

            if (d == TradeDirection.Short &&
                vp < -0.35m)
                score += 2;

            return score;
        }


        // ================= MAIN ENGINE =================
        public static bool GenerateDetailed(string symbol, string timeframe, List<Candle> candles, IndicatorSnapshot ind, IndicatorSnapshot htf, RiskConfig risk, TradeMode mode, out SignalResult signal, out string reason)
        {
            signal = null;
            reason = "";
            // ================= DATA =================
            if (candles == null)
            {
                reason = "NO_DATA_CANDLES_NULL";
                return true;
            }

            if (candles.Count < 120)
            {
                reason = $"NO_DATA_BARS_{candles.Count}";
                return true;
            }

            if (ind == null)
            {
                reason = "NO_DATA_IND_NULL";
                return true;
            }

            decimal atr =
                ATR(ind);

            // ================= LOW ATR FILTER =================
            if (atr <= 0.000001m)
            {
                reason = "LOW_ATR";
                return true;
            }

            // ================= EMA TREND =================
            TradeDirection emaBias = EMA(ind);


            TradeDirection structureBias =
                Structure(candles);

            decimal momentumRaw =
                Momentum(candles, atr);

            decimal vp =
                VolumePressure(candles);

            int longVotes = 0;
            int shortVotes = 0;

            // ================= EMA =================

            if (emaBias == TradeDirection.Long)
                longVotes += 3;

            if (emaBias == TradeDirection.Short)
                shortVotes += 3;

            // ================= STRUCTURE =================

            if (structureBias == TradeDirection.Long)
                longVotes += 3;

            if (structureBias == TradeDirection.Short)
                shortVotes += 3;

            // ================= MOMENTUM =================

            if (momentumRaw > 1.50m)
                longVotes += 2;

            if (momentumRaw < -1.50m)
                shortVotes += 2;

            // ================= VOLUME =================

            if (vp > 0.30m)
                longVotes += 1;

            if (vp < -0.30m)
                shortVotes += 1;

            // ================= CONFLICT KILLER =================

            bool majorConflict =
                emaBias != TradeDirection.None &&
                structureBias != TradeDirection.None &&
                emaBias != structureBias;

            if (majorConflict)
            {
                longVotes--;
                shortVotes--;
            }

            TradeDirection bias =
      longVotes >= 3
      ? TradeDirection.Long
      : shortVotes >= 3
      ? TradeDirection.Short
      : TradeDirection.None;

            if (bias == TradeDirection.None)
            {
                reason = "NO_BIAS";
                return true;
            }

            // ================= HTF FILTER =================
            TradeDirection htfBias =
                EMA(htf);

            bool htfConflict =
    htfBias != TradeDirection.None &&
    htfBias != bias;

            // ================= HTF CONFIRMATION (HARD GATE) =================
            // Only reject if HTF explicitly disagrees.
            // If HTF is None, allow the 15m trend to continue.
            if (htfBias != TradeDirection.None &&
                htfBias != bias)
            {
                reason = $"HTF_NOT_CONFIRMED | 15M_BIAS={bias} | 1H_BIAS={htfBias}";
                return true;
            }


            // ================= CHOP FILTER =================
            if (IsChoppy(candles))
            {
                reason = "CHOPPY_MARKET";
                return true;
            }

            // ================= TREND FILTER =================
            bool weakTrend = !StrongTrend(candles, bias, atr);

            // ================= EMA SLOPE FILTER =================
            bool emaSlopeFail = !EMASlopeAligned(ind, bias);

            // ================= EXHAUSTED FILTER =================
            bool exhausted =
    ExhaustedMove(
        candles,
        atr,
        bias);

            // ================= LATE EXPANSION FILTER =================
            bool lateExpansion =
     IsLateExpansion(
         candles,
         atr);

            var last = candles[^2];

            decimal body =
            Math.Abs(last.Close - last.Open);

            decimal upperWick =
            last.High -
            Math.Max(last.Close, last.Open);

            decimal lowerWick =
            Math.Min(last.Close, last.Open) -
            last.Low;

            bool breakoutReject = false;

            if (bias == TradeDirection.Long)
            {
                breakoutReject =
                    upperWick > body * 1.8m &&
                    Momentum(candles, atr) > 3.2m;
            }
            else
            {
                breakoutReject =
                    lowerWick > body * 1.8m &&
                    Momentum(candles, atr) < -3.2m;
            }

            // ================= FAKE BREAKOUT FILTER =================
            bool fakeBreakout = FakeBreakout(
         candles,
         bias);


            bool agedMove = IsAgedMove(
        candles,
        bias);

            bool extremeMove = IsExtremeDump(
        candles,
        bias,
        atr);

            bool recentPump = RecentPumpFilter(
        candles,
        bias,
        atr);

            decimal power = PowerScore(
        candles,
        bias,
        atr);

            bool lowPower = power < 3;

            MarketState state = DetectMarketState(
        candles,
        bias,
        atr);

            // ================= RANGE =================
            var lastRange = candles.TakeLast(25).ToList();

            decimal high = lastRange.Max(x => x.High);

            decimal low = lastRange.Min(x => x.Low);

            RangeHigh[symbol] = high;
            RangeLow[symbol] = low;
            RangeTime[symbol] = DateTime.UtcNow;

            decimal fusion = FusionScore(candles, ind, bias, high, low, atr);


            string diag =
            $"FUSION={fusion:0.0} | " +
            $"EMA={emaBias} | " +
            $"STR={structureBias} | " +
            $"HTF_CONFLICT={htfConflict} | " +
            $"WEAK_TREND={weakTrend} | " +
            $"EMA_SLOPE_FAIL={emaSlopeFail} | " +
            $"EXHAUSTED={exhausted} | " +
            $"LATE_EXP={lateExpansion} | " +
            $"FAKE_BO={fakeBreakout} | " +
            $"AGED={agedMove} | " +
            $"EXTREME={extremeMove} | " +
            $"MARKET={state} | " +
            $"LOWPOWER={lowPower}";

            // ================= SOFT PENALTIES =================
            if (exhausted)
                fusion -= 6;

            if (lateExpansion)
                fusion -= 6;

            if (fakeBreakout)
                fusion -= 10;

            if (breakoutReject)
                fusion -= 12;

            if (agedMove)
                fusion -= 8;

            if (extremeMove)
                fusion -= 10;

            if (recentPump)
            {
                reason = $"RECENT_PUMP | FUSION_PRE={fusion:0.0} | BIAS={bias} | EMA={emaBias} | STR={structureBias}";
                return true;
            }

            if (weakTrend)
                fusion -= 6;

            if (emaSlopeFail)
                fusion -= 8;

            if (lowPower)
                fusion -= 4;

            if (structureBias != TradeDirection.None && structureBias != bias)
            {
                fusion -= 20;
            }

            switch (state)
            {
                case MarketState.Trend:
                    fusion += 3;
                    break;

                case MarketState.Pullback:
                    fusion += 5;
                    break;

                case MarketState.Range:
                    reason = "RANGE_MARKET";
                    return true;

                case MarketState.Exhausted:
                    reason = "EXHAUSTED_MARKET";
                    return true;
            }

            fusion = Math.Clamp(fusion, 0m, 100m);

            if (exhausted &&
     lateExpansion &&
     fusion < 75)
            {
                reason = $"LATE_MOVE | {diag}";
                return true;
            }

            if (breakoutReject &&
    fusion < 75)
            {
                reason = "BREAKOUT_EXHAUSTED";
                return true;
            }

            if (fusion < 50)
            {
                reason = $"LOW_FUSION_SCORE | {diag}";
                return true;
            }

            if (IsExitZone(
                candles,
                high,
                low))
            {
                reason = $"EXIT_ZONE | {diag}";
                return true;
            }



            decimal move = Math.Abs(candles[^2].Close - candles[^8].Close);
            if (move > atr * 8.0m)
            {
                reason = $"OVER_EXTENDED | {diag}";
                return true;
            }

            // ================= FINAL DIRECTION =================
            TradeDirection finalDir =
                bias;

            // ================= ENTRY =================
            decimal entry;

            var live =
                candles[^1];

            var confirmed =
                candles[^2];

            decimal livePrice =
                live.Close;

            ////// ================= MANUAL RETEST ENTRY =================
            ////// ================= SMART RETRACE ENTRY =================
            ////if (Structure(candles) == bias)
            ////    structureStrength++;

            ////if (StrongTrend(candles, bias, atr))
            ////    structureStrength++;

            ////if (PowerScore(candles, bias, atr) >= 5)
            ////    structureStrength++;

            decimal retraceFactor =
             state switch
             {
                 MarketState.StrongTrend => 0.10m,

                 MarketState.Trend => 0.20m,

                 MarketState.Pullback => 0.35m,

                 MarketState.Range => 0.50m,

                 _ => 0.30m
             };

            if (finalDir ==
                TradeDirection.Long)
            {
                entry =
                    confirmed.Close -
                    (atr * retraceFactor);
            }
            else
            {
                entry =
                    confirmed.Close +
                    (atr * retraceFactor);
            }



            decimal lockedEntry = entry;

            // ================= LIVE DISTANCE FILTER =================

            decimal liveDistance =
                Math.Abs(
                    livePrice -
                    lockedEntry);

            decimal maxDistance =
  state switch
  {
      MarketState.StrongTrend => atr * 4.50m,

      MarketState.Trend => atr * 4.00m,

      MarketState.Pullback => atr * 3.00m,

      MarketState.Range => atr * 2.20m,

      _ => atr * 2.50m
  };

            if (liveDistance > maxDistance)
            {
                reason = $"ENTRY_TOO_FAR | DIST={liveDistance:0.######} | MAX={maxDistance:0.######} | {diag}";
                return true;
            }



            // ================= STOP LOSS =================
            decimal sl;

            if (finalDir == TradeDirection.Long)
            {
                sl =
                RecentSwingLow(candles) -
                (atr * 0.40m);
            }
            else
            {
                sl =
                RecentSwingHigh(candles) +
                (atr * 0.40m);
            }

            // ================= RISK FILTER =================
            decimal riskDistance = Math.Abs(lockedEntry - sl);

            if (riskDistance > atr * 4.0m)
            {
                reason = $"RISK_TOO_HIGH | RISK_DIST={riskDistance:0.######} | MAX={atr * 4.0m:0.######} | {diag}";
                return true;
            }

            // ================= TAKE PROFITS =================
            decimal tp1 =
      lockedEntry +
      (finalDir == TradeDirection.Long
      ? riskDistance * 1.00m
      : -riskDistance * 1.00m);

            decimal tp2 =
                lockedEntry +
                (finalDir == TradeDirection.Long
                ? riskDistance * 1.60m
                : -riskDistance * 1.60m);

            decimal tp3 =
                lockedEntry +
                (finalDir == TradeDirection.Long
                ? riskDistance * 2.40m
                : -riskDistance * 2.40m);

            // ================= RR FILTER =================
            decimal reward =
                Math.Abs(
                    tp2 - lockedEntry);

            decimal rr =
                reward /
                (riskDistance + 0.0001m);

            if (rr < 1.30m)
            {
                reason = $"RR_TOO_LOW | RR={rr:0.00} | {diag}";
                return true;
            }

            if (fusion >= 80 && rr < 1.60m)
            {
                fusion -= 5;
            }

            decimal entryScore =
                EntryScore(
                    candles,
                    finalDir,
                    atr);

            // ================= SIGNAL =================
            signal = new SignalResult
            {
                Symbol = symbol,

                Timeframe = timeframe,

                SignalTime = DateTime.UtcNow,

                Direction = finalDir,

                Entry = lockedEntry,

                StopLoss = sl,

                TakeProfit1 = tp1,
                TakeProfit2 = tp2,
                TakeProfit3 = tp3,

                RiskRewardRatio2 = rr,

                Confidence =
                    (int)fusion,

                TradeGrade =
                    (fusion >= 80 && rr >= 1.60m)
                        ? "A+" :
                    (fusion >= 72 && rr >= 1.45m)
                        ? "A" :
                    (fusion >= 55)
                        ? "B"
                        : "C",

                SignalColor =
                    fusion >= 80
                    ? "GREEN"
                    : fusion >= 70
                    ? "YELLOW"
                    : "RED",

                Decision =
                    "SignalEngine_V121",

                EntryQuality =
                    entryScore >= 80
                    ? "SNIPER"
                    : entryScore >= 70
                    ? "GOOD"
                    : "LATE",

                ATR = atr,

                Reason =
    $"FUSION={fusion:0.0} | ATR={atr:0.0000} | RR={rr:0.00} | EMA={EMA(ind)} | HTF={htfBias} | STR={Structure(candles)} | EXIT={ExitZonePressure(candles, high, low):0.0}" +
    $" | STATE={state}" + 
    (recentPump ? " | PUMP" : "")
            };

            lock (_lock)
            {

            }

            return true;
        }



    }
}