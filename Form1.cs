using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TechBot.API;
using TechBot.ENGINE;
using TechBot.MODELS;

namespace TechBot
{

    public partial class Form1 : Form
    {
        private const string TF = "15m";

        private bool _engineReady;
        private bool _isScanning;

        private int _totalSymbols;
        private int _totalScanTasks;
        private int _scannedSymbols;
        private int _rejectionCount;
        private readonly string _signalLogFile =
    Path.Combine(
        Application.StartupPath,
        "SignalLog.csv");
        private DateTime _lastProgressUpdate =
            DateTime.MinValue;

        private DateTime _lastHeatUpdate =
            DateTime.MinValue;

        private readonly BinanceFuturesService _binance =
            new();

        private readonly List<string> _symbols =
            new();

        private readonly List<SignalResult> _signals =
            new();

        private readonly Dictionary<string, SignalResult>
            _signalMap = new();

        private readonly ConcurrentDictionary<string, string>
            _reasonMap = new();

        private readonly ConcurrentDictionary<string, decimal>
            _heat = new();

        private readonly object _lock = new();

        private CancellationTokenSource _cts;


        private void LogSignal(
    SignalResult signal)
        {
            try
            {
                bool exists =
                    File.Exists(_signalLogFile);

                using var sw =
                    new StreamWriter(
                        _signalLogFile,
                        true);

                if (!exists)
                {
                    sw.WriteLine(
                        "Time,Symbol,Direction,Grade,Fusion,Entry,SL,TP1,TP2,TP3,RR,ATR,EntryQuality");
                }

                sw.WriteLine(
                    $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}," +
                    $"{signal.Symbol}," +
                    $"{signal.Direction}," +
                    $"{signal.TradeGrade}," +
                    $"{signal.Confidence}," +
                    $"{signal.Entry}," +
                    $"{signal.StopLoss}," +
                    $"{signal.TakeProfit1}," +
                    $"{signal.TakeProfit2}," +
                    $"{signal.TakeProfit3}," +
                    $"{signal.RiskRewardRatio2}," +
                    $"{signal.ATR}," +
                    $"{signal.EntryQuality}");
            }
            catch
            {
            }
        }

        private static void EnableDoubleBuffer(Control control)
        {
            typeof(Control)
                .GetProperty(
                    "DoubleBuffered",
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance)
                ?.SetValue(control, true, null);
        }


        public Form1()
        {
            InitializeComponent();

            Load += Form1_Load;

            btnScanAll.Click += btnScanAll_Click;
            btnAnalyzeSelected.Click += btnAnalyzeSelected_Click;
            btnExecuteTrade.Click += btnExecuteTrade_Click;
            btnSaveSignals.Click += btnSaveSignals_Click;

            FormClosing += (s, e) => OutcomeTracker.Stop();
        }

        private void UI(Action a)
        {
            if (IsDisposed || Disposing)
                return;

            try
            {
                if (InvokeRequired)
                    BeginInvoke(a);
                else
                    a();
            }
            catch
            {

            }
        }

        private async void Form1_Load(
            object sender,
            EventArgs e)
        {
            InitSignalColumns();
            InitRejectColumns();
            InitHeatmap();
            InitListViews();
            StartClock();

            EnableDoubleBuffer(lvSignals);
            EnableDoubleBuffer(lstRejected);

            lblProgress.Text =
                "INITIALIZING ENGINE...";

            await LoadSymbols();

            if (_symbols.Count == 0)
            {
                lblProgress.Text = "NO SYMBOLS";
                return;
            }

            try
            {
                foreach (var s in _symbols.Take(5))
                {
                    await SafeGetCandles(s, TF);
                    await Task.Delay(150);
                }
            }
            catch
            {

            }

            _engineReady = true;

            OutcomeTracker.Init(
                Application.StartupPath,
                (sym, tf) => SafeGetCandles(sym, tf));

            OutcomeTracker.Start();

            lblProgress.Text =
                $"READY | {_symbols.Count} SYMBOLS";
        }

        private void InitListViews()
        {
            lvSignals.View = View.Details;
            lvSignals.FullRowSelect = true;
            lvSignals.GridLines = true;

            lstRejected.View = View.Details;
            lstRejected.FullRowSelect = true;
            lstRejected.GridLines = true;
        }

        private void InitSignalColumns()
        {
            lvSignals.Columns.Clear();

            lvSignals.Columns.Add("Symbol", 120);
            lvSignals.Columns.Add("TF", 50);
            lvSignals.Columns.Add("Direction", 80);
            lvSignals.Columns.Add("Grade", 60);
            lvSignals.Columns.Add("Score", 60);
            lvSignals.Columns.Add("Entry", 120);
            lvSignals.Columns.Add("TP1", 120);
            lvSignals.Columns.Add("TP2", 120);
            lvSignals.Columns.Add("TP3", 120);
            lvSignals.Columns.Add("SL", 120);
            lvSignals.Columns.Add("Reason", 320);
        }

        private void InitRejectColumns()
        {
            lstRejected.Columns.Clear();

            lstRejected.Columns.Add("Symbol", 120);
            lstRejected.Columns.Add("TF", 60);
            lstRejected.Columns.Add("Reason", 650);
        }

        private void InitHeatmap()
        {
            dgvHeatmap.Columns.Clear();

            dgvHeatmap.Columns.Add("Symbol", "Symbol");
            dgvHeatmap.Columns.Add("Score", "Score");
            dgvHeatmap.Columns.Add("Rank", "Rank");
            dgvHeatmap.Columns.Add("Dir", "Dir");
            dgvHeatmap.Columns.Add("Status", "Status");
        }

        private void StartClock()
        {
            var timer =
                new System.Windows.Forms.Timer();

            timer.Interval = 1000;

            timer.Tick += (s, e) =>
            {
                lblTime.Text =
                    DateTime.Now.ToString("HH:mm:ss");

                lblSession.Text =
                    DateTime.UtcNow.Hour < 8
                    ? "ASIA"
                    : DateTime.UtcNow.Hour < 13
                    ? "LONDON"
                    : DateTime.UtcNow.Hour < 17
                    ? "NY"
                    : "CLOSE";
            };

            timer.Start();
        }

        private async Task LoadSymbols()
        {
            try
            {
                var data =
                    await _binance
                    .LoadUsdtPerpetualSymbolsAsync();

                if (data == null)
                    return;

                _symbols.Clear();

                _symbols.AddRange(
                    data.Select(x => x.Symbol)
                    .Distinct());

                _totalSymbols =
                    _symbols.Count;

                UI(() =>
                {
                    lstSymbols.Items.Clear();

                    lstSymbols.Items.AddRange(
                        _symbols.ToArray());
                });
            }
            catch
            {

            }
        }

        private async Task<List<Candle>>
            SafeGetCandles(
                string symbol,
                string timeframe)
        {
            try
            {
                var task =
                    _binance.GetFuturesCandlesAsync(
                        symbol,
                        timeframe,
                        300);

                var completed =
                    await Task.WhenAny(
                        task,
                        Task.Delay(5000));

                if (completed != task)
                    return null;

                return await task;
            }
            catch
            {
                return null;
            }
        }

        private async Task RunScan()
        {
            if (_symbols.Count == 0)
            {
                MessageBox.Show(
                    "Symbols not loaded yet");

                return;
            }

            if (_isScanning)
                return;

            _isScanning = true;

            _cts?.Cancel();

            _cts =
                new CancellationTokenSource();

            var token = _cts.Token;

            ResetState();

            // One timeframe per symbol (15m only).
            _totalScanTasks = _symbols.Count;

            // LOWER THREADS = FRESHER SIGNALS
            var sem =
                new SemaphoreSlim(4);

            try
            {
                // 15m only. 1h is used purely for confirmation (see
                // the hard HTF_NOT_CONFIRMED gate in the engine) — it
                // is never scanned as its own independent signal
                // timeframe. 5m scanning was removed; it diluted setup
                // quality without reliably adding usable volume.
                var timeframesToScan = new[] { TF };

                var tasks =
                    _symbols.SelectMany(symbol =>
                        timeframesToScan.Select(async tf =>
                        {
                            await sem.WaitAsync(token);

                            try
                            {
                                if (token.IsCancellationRequested)
                                    return;

                                await ScanOneSymbolTimeframe(symbol, tf);
                            }
                            catch (Exception ex)
                            {
                                Reject(symbol,
                                    "SCAN_ERROR: " +
                                    ex.Message,
                                    tf);
                            }
                            finally
                            {
                                Interlocked.Increment(
                                    ref _scannedSymbols);

                                UpdateProgress();

                                sem.Release();
                            }
                        }));

                await Task.WhenAll(tasks);
            }
            finally
            {
                _isScanning = false;

                UI(() =>
                {
                    lblProgress.Text =
                        $"DONE | SIG {_signals.Count} | REJ {_rejectionCount}";
                });
            }
        }

        // Runs the full pipeline (data fetch -> indicators -> engine ->
        // live safety -> display) for one symbol on one timeframe. This
        // is exactly the logic that used to be inline in RunScan, now
        // parameterized so it can run for 15m and 5m without duplicating
        // the filter/display code and risking the two copies drifting
        // out of sync over time.
        private async Task ScanOneSymbolTimeframe(string symbol, string timeframe)
        {
            var candles =
                await SafeGetCandles(
                    symbol,
                    timeframe);

            if (candles == null ||
                candles.Count < 120)
            {
                Reject(symbol, "NO_DATA", timeframe);
                return;
            }

            if ((DateTime.UtcNow -
                candles[^2].Time)
                .TotalMinutes > 45)
            {
                Reject(symbol, "STALE_DATA", timeframe);
                return;
            }

            var htfCandles =
                await SafeGetCandles(
                    symbol,
                    "1h");

            if (htfCandles == null ||
                htfCandles.Count < 100)
            {
                Reject(symbol, "HTF_NO_DATA", timeframe);
                return;
            }

            var ind =
                IndicatorEngine
                .BuildSnapshot(candles);

            var htf =
                IndicatorEngine
                .BuildSnapshot(htfCandles);

            if (ind == null ||
                htf == null)
            {
                Reject(symbol,
                    "INDICATOR_NULL",
                    timeframe);

                return;
            }

            SignalResult signal = null;

            string reason = "";

            try
            {
                SignalEngine_V120_Test
                    .GenerateDetailed(
                        symbol,
                        timeframe,
                        candles,
                        ind,
                        htf,
                        GetRisk(),
                        TradeMode.ManualSafe,
                        out signal,
                        out reason
                    );
            }
            catch (Exception ex)
            {
                reason =
                    "ENGINE_CRASH: " +
                    ex.Message;
            }

            if (string.IsNullOrWhiteSpace(reason))
                reason = "FILTERED";

            _reasonMap[$"{symbol}_{timeframe}"] = reason;

            if (signal != null &&
                signal.IsValid)
            {
                // ================= LIVE SAFETY =================

                decimal livePrice =
                    candles[^1].Close;

                // PREVENT LATE ENTRIES
                var entryAnalysis =
                   EntryTimingEngine.Analyze(
                       signal.Entry,
                       livePrice,
                       signal.ATR,
                       signal.Direction);

                if (!entryAnalysis.IsTradable)
                {
                    Reject(symbol,
                        "LIVE_TOO_FAR",
                        timeframe);

                    return;
                }

                lock (_lock)
                {
                    _signalMap[signal.Symbol] =
                        signal;

                    _signals.RemoveAll(
                        x => x.Symbol ==
                        signal.Symbol &&
                        x.Timeframe ==
                        signal.Timeframe);

                    _signals.Add(signal);

                    LogSignal(signal);

                    OutcomeTracker.Register(signal);

                    _signals.Sort((a, b) =>
                        b.Confidence.CompareTo(
                            a.Confidence));
                }

                UI(() =>
                {
                    lvSignals.BeginUpdate();

                    for (int i =
                        lvSignals.Items.Count - 1;
                        i >= 0;
                        i--)
                    {
                        if (lvSignals.Items[i]
                            .Text ==
                            signal.Symbol &&
                            lvSignals.Items[i]
                            .SubItems[1].Text ==
                            signal.Timeframe)
                        {
                            lvSignals.Items
                                .RemoveAt(i);
                        }
                    }

                    lvSignals.Items.Add(
                        new ListViewItem(new[]
                        {
                            signal.Symbol,
                            signal.Timeframe,
                            signal.Direction.ToString(),
                            signal.TradeGrade,
                            signal.Confidence.ToString("0"),
                            signal.Entry.ToString("0.########"),
                            signal.TakeProfit1.ToString("0.########"),
                            signal.TakeProfit2.ToString("0.########"),
                            signal.TakeProfit3.ToString("0.########"),
                            signal.StopLoss.ToString("0.########"),
                            signal.Reason
                        }));

                    lvSignals.EndUpdate();
                });

                UpdateHeat(
                    signal.Symbol,
                    signal.Confidence);
            }
            else
            {
                Reject(symbol, reason, timeframe);
            }
        }

        private void Reject(
            string symbol,
            string reason,
            string timeframe = null)
        {
            Interlocked.Increment(
                ref _rejectionCount);

            AddReject(symbol, reason, timeframe ?? TF);

            UpdateHeat(symbol, 0);
        }

        private void ResetState()
        {
            _signals.Clear();
            _signalMap.Clear();
            _heat.Clear();
            _reasonMap.Clear();

            _scannedSymbols = 0;
            _rejectionCount = 0;

            UI(() =>
            {
                lvSignals.BeginUpdate();

                lvSignals.Items.Clear();

                lvSignals.EndUpdate();

                lstRejected.Items.Clear();

                dgvHeatmap.Rows.Clear();

                progressScan.Value = 0;

                lblProgress.Text = "SCANNING...";

                lblEntryState.Text = "";
            });
        }

        private void AddReject(
            string symbol,
            string reason,
            string timeframe = null)
        {
            UI(() =>
            {
                lstRejected.Items.Add(
                    new ListViewItem(new[]
                    {
                        symbol,
                        timeframe ?? TF,
                        reason
                    }));
            });
        }

        private void UpdateProgress()
        {
            if ((DateTime.UtcNow -
                _lastProgressUpdate)
                .TotalMilliseconds < 250)
            {
                return;
            }

            _lastProgressUpdate =
                DateTime.UtcNow;

            UI(() =>
            {
                if (_totalScanTasks <= 0)
                    return;

                int percent =
                    (int)((double)
                    _scannedSymbols /
                    _totalScanTasks * 100);

                progressScan.Value =
                    Math.Max(
                        0,
                        Math.Min(100, percent));
            });
        }

        private void UpdateHeat(
            string symbol,
            decimal score)
        {
            _heat[symbol] = score;

            if ((DateTime.UtcNow -
                _lastHeatUpdate)
                .TotalMilliseconds < 2500)
            {
                return;
            }

            _lastHeatUpdate =
                DateTime.UtcNow;

            UI(() =>
            {
                dgvHeatmap.Rows.Clear();

                var top =
                    _heat.OrderByDescending(
                        x => x.Value)
                    .Take(15)
                    .ToList();

                int rank = 1;

                foreach (var h in top)
                {
                    dgvHeatmap.Rows.Add(
                        h.Key,
                        h.Value.ToString("0"),
                        rank++,
                        "AUTO",
                        h.Value >= 85
                        ? "STRONG"
                        : h.Value >= 70
                        ? "WATCH"
                        : "WEAK");
                }
            });
        }

        private async void btnScanAll_Click(
            object sender,
            EventArgs e)
        {
            if (_isScanning)
                return;

            if (!_engineReady)
            {
                MessageBox.Show(
                    "Engine still initializing...");

                return;
            }

            await RunScan();
        }

        private async void btnAnalyzeSelected_Click(
            object sender,
            EventArgs e)
        {
            if (lvSignals.SelectedItems.Count == 0)
                return;

            string symbol =
                lvSignals.SelectedItems[0]
                .SubItems[0]
                .Text;

            if (!_signalMap.TryGetValue(
                symbol,
                out var s))
            {
                return;
            }

            // SIGNAL EXPIRY
            if ((DateTime.UtcNow - s.SignalTime)
                .TotalMinutes > 15)
            {
                MessageBox.Show(
                    "SIGNAL EXPIRED\n\nRun Scan Again");

                lblEntryState.Text =
                    "ENTRY STATUS: EXPIRED";

                return;
            }


            // ================= LIVE DATA =================

            var candles =
                await SafeGetCandles(
                    symbol,
                    TF);

            if (candles == null ||
                candles.Count < 120)
            {
                MessageBox.Show(
                    "LIVE DATA FAILED");

                return;
            }

            // ================= HTF =================

            var htfCandles =
                await SafeGetCandles(
                    symbol,
                    "1h");

            if (htfCandles == null ||
                htfCandles.Count < 100)
            {
                MessageBox.Show(
                    "HTF FAILED");

                return;
            }

            // ================= INDICATORS =================

            var ind =
                IndicatorEngine
                .BuildSnapshot(candles);

            var htf =
                IndicatorEngine
                .BuildSnapshot(htfCandles);

            if (ind == null ||
                htf == null)
            {
                MessageBox.Show(
                    "INDICATOR FAILED");

                return;
            }

            // ================= REVALIDATE =================

            SignalResult latestSignal =
                null;

            string latestReason =
                "";

            try
            {
                SignalEngine_V120_Test
                    .GenerateDetailed(
                        symbol,
                        TF,
                        candles,
                        ind,
                        htf,
                        GetRisk(),
                        TradeMode.ManualSafe,
                        out latestSignal,
                        out latestReason
                    );
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message);

                return;
            }

            // ================= SIGNAL DEAD =================

            if (latestSignal == null)
            {
                MessageBox.Show(
                    "SIGNAL INVALID NOW\n\n" +
                    latestReason);

                lblEntryState.Text =
                    "ENTRY STATUS: INVALID";

                return;
            }


            // SIGNAL DECAY FILTER

            if (latestSignal.Confidence < 78)
            {
                MessageBox.Show(
                    $"SIGNAL WEAKENED\n\n" +
                    $"Current Score: {latestSignal.Confidence}");

                lblEntryState.Text =
                    "ENTRY STATUS: WEAK";

                return;
            }


            s = latestSignal;

            decimal currentPrice =
                candles[^1].Close;

            decimal atr =
                s.ATR > 0
                ? s.ATR
                : 0.0001m;

            ////////decimal liveDistance =
            ////////    Math.Abs(
            ////////        currentPrice -
            ////////        s.Entry);

            // ================= TOO FAR =================

            var entryAnalysis =
                EntryTimingEngine.Analyze(
                    s.Entry,
                    currentPrice,
                    atr,
                    s.Direction);

            if (!entryAnalysis.IsTradable)
            {
                MessageBox.Show(
                    entryAnalysis.Reason);

                lblEntryState.Text =
                    "ENTRY STATUS: LATE";

                return;
            }
            // ================= LATE =================



            txtEntry.Text =
                s.Entry.ToString("0.########");

            txtSL.Text =
                s.StopLoss.ToString("0.########");

            txtTP1.Text =
                s.TakeProfit1.ToString("0.########");

            txtTP2.Text =
                s.TakeProfit2.ToString("0.########");

            txtTP3.Text =
                s.TakeProfit3.ToString("0.########");

            txtSignalType.Text =
                s.Direction.ToString();

            txtZone.Text =
                s.TradeGrade;

            txtReason.Text =
                s.Reason;

            txtReason.Text +=
             $" | LIVE SCORE={s.Confidence}";

            switch (entryAnalysis.State)
            {
                case EntryTimingEngine.EntryState.PERFECT:

                    lblEntryState.Text =
                        "ENTRY STATUS: PERFECT";

                    MessageBox.Show(
                        "PERFECT ENTRY");
                    break;

                case EntryTimingEngine.EntryState.EARLY:

                    lblEntryState.Text =
                        "ENTRY STATUS: EARLY";

                    MessageBox.Show(
                        "EARLY ENTRY");
                    break;

                case EntryTimingEngine.EntryState.LATE:

                    lblEntryState.Text =
                        "ENTRY STATUS: LATE";

                    MessageBox.Show(
                        "ENTRY TOO LATE");
                    break;
            }
        }

        private void btnExecuteTrade_Click(
            object sender,
            EventArgs e)
        {
            MessageBox.Show(
                "Manual Mode Only");
        }

        private void btnSaveSignals_Click(
            object sender,
            EventArgs e)
        {
            MessageBox.Show(
                $"Saved {_signals.Count} signals");
        }

        // =================================================================
        // OUTCOME STATS VIEW
        // ---------------------------------------------------------------
        // Not wired to any button yet — wire this to whichever button or
        // menu item you want (e.g. a new "Stats" button) so you can pull
        // up real win-rate numbers on demand. Currently pending signals
        // count and resolved win rate both come straight from
        // OutcomeLog.csv / PendingOutcomes.csv on disk.
        // =================================================================
        private void ShowOutcomeStats()
        {
            var stats = OutcomeTracker.GetStats();

            var sb = new StringBuilder();

            sb.AppendLine($"PENDING (still tracking): {OutcomeTracker.PendingCount}");
            sb.AppendLine();
            sb.AppendLine($"RESOLVED: {stats.TotalResolved}");
            sb.AppendLine($"WINS (any TP hit): {stats.Wins}");
            sb.AppendLine($"LOSSES (SL hit): {stats.Losses}");
            sb.AppendLine($"EXPIRED (no result in 48h): {stats.Expired}");
            sb.AppendLine();
            sb.AppendLine($"WIN RATE: {stats.WinRatePercent}%");

            if (stats.ByGrade.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("BY GRADE:");

                foreach (var kv in stats.ByGrade.OrderByDescending(x => x.Key))
                {
                    decimal pct = kv.Value.total > 0
                        ? Math.Round(100m * kv.Value.wins / kv.Value.total, 1)
                        : 0;

                    sb.AppendLine($"  {kv.Key}: {kv.Value.wins}/{kv.Value.total} ({pct}%)");
                }
            }

            MessageBox.Show(
                sb.ToString(),
                "Signal Outcome Stats",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        private RiskConfig GetRisk() => new()
        {
            RiskPerTradePercent = 0.75m,
            MaxLeverage = 10m,
            MinRR = 1.20m,
            UseATRStop = true,
            ATRMultiplier = 1.5m
        };



        private void btnExportCsv_Click(
      object sender,
      EventArgs e)
        {
            try
            {
                using SaveFileDialog sfd =
                    new SaveFileDialog();

                sfd.Filter =
                    "CSV Files (*.csv)|*.csv";

                sfd.FileName =
                    $"Signals_{DateTime.Now:yyyyMMdd_HHmmss}.csv";

                if (sfd.ShowDialog() != DialogResult.OK)
                    return;

                using StreamWriter sw =
                    new StreamWriter(
                        sfd.FileName,
                        false,
                        Encoding.UTF8);

                sw.WriteLine(
                    "Time,Symbol,Direction,Grade,Fusion,Entry,TP1,TP2,TP3,SL,Reason");

                foreach (ListViewItem item in lvSignals.Items)
                {
                    string[] cols =
                        item.SubItems
                            .Cast<ListViewItem.ListViewSubItem>()
                            .Select(x =>
                                $"\"{x.Text.Replace("\"", "\"\"")}\"")
                            .ToArray();

                    sw.WriteLine(
                        string.Join(",", cols));
                }

                MessageBox.Show(
                    "CSV Export Complete",
                    "TechBot",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    ex.Message,
                    "Export Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }



        private void btnExportRejectCsv_Click(object sender, EventArgs e)
        {
            try
            {
                using SaveFileDialog sfd = new SaveFileDialog();

                sfd.Filter = "CSV Files (*.csv)|*.csv";
                sfd.FileName =
                    $"Rejects_{DateTime.Now:yyyyMMdd_HHmmss}.csv";

                if (sfd.ShowDialog() != DialogResult.OK)
                    return;

                StringBuilder sb = new();

                sb.AppendLine("Symbol,TF,Reason");

                foreach (ListViewItem item in lstRejected.Items)
                {
                    string symbol =
                        item.SubItems.Count > 0
                        ? item.SubItems[0].Text
                        : "";

                    string tf =
                        item.SubItems.Count > 1
                        ? item.SubItems[1].Text
                        : "";

                    string reason =
                        item.SubItems.Count > 2
                        ? item.SubItems[2].Text
                        : "";

                    string reasonQuoted =
                        "\"" + reason.Replace("\"", "\"\"") + "\"";

                    sb.AppendLine(
                        $"{symbol},{tf},{reasonQuoted}");
                }

                File.WriteAllText(
                    sfd.FileName,
                    sb.ToString());

                MessageBox.Show(
                    "Reject CSV Exported");
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message);
            }
        }

        private void splitContainer4_Panel1_Paint(object sender, PaintEventArgs e)
        {

        }

        private void button1_Click(object sender, EventArgs e)
        {

        }


    }
}