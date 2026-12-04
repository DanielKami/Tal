// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// UI progress reporting helper: progress of one long operation in the status bar (since 3.7.8).

using Tal.GUI;

namespace Tal.Utils
{
    /// <summary>
    /// Progress of one long operation in the status bar of the main window: 0–100 % with a short text
    /// ("Title: stage"). Thread-safe (calls from Task.Run / Parallel.For are fine), throttled through
    /// <see cref="ProgressReporter"/>, never goes backwards, and the bar is reset to 0 when the operation
    /// ends (<see cref="End"/> or Dispose). Stages of an operation map their own 0–1 progress into a part
    /// of the bar with <see cref="Range"/>.
    /// </summary>
    public sealed class StatusProgress : IDisposable
    {
        private readonly string _title;
        private readonly object _lock = new object();
        private int _percent = -1;
        private int _ended;

        private StatusProgress(string title)
        {
            _title = string.IsNullOrWhiteSpace(title) ? "Working" : title;
        }

        /// <summary>Starts the progress of an operation (0 %).</summary>
        public static StatusProgress Begin(string title)
        {
            ProgressReporter.Reset();
            var p = new StatusProgress(title);
            MainForm.Instance?.SetProgressIndeterminateSafe(false);
            p.Report(0f);
            return p;
        }

        /// <summary>Progress of the whole operation, fraction 0–1, with an optional stage text.</summary>
        public void Report(float fraction, string? stage = null)
        {
            if (Volatile.Read(ref _ended) != 0 || float.IsNaN(fraction)) return;
            int pct = (int)Math.Floor(100f * Math.Clamp(fraction, 0f, 1f));
            lock (_lock)
            {
                if (pct < _percent) pct = _percent;
                _percent = pct;
            }
            string msg = string.IsNullOrEmpty(stage) ? _title + "..." : _title + ": " + stage;
            ProgressReporter.Report(pct, msg, logToDebug: false);
        }

        /// <summary>Progress in percent (0–100) of the whole operation.</summary>
        public void ReportPercent(float percent, string? stage = null) => Report(percent / 100f, stage);

        /// <summary>Callback for a stage: its fraction 0–1 is mapped to [from, to] of the bar.</summary>
        public Action<float> Range(float from, float to, string? stage = null)
            => f => Report(from + (to - from) * Math.Clamp(float.IsNaN(f) ? 0f : f, 0f, 1f), stage);

        /// <summary>Callback for a stage with its own text: fraction 0–1 mapped to [from, to].</summary>
        public Action<string, float> RangeWithText(float from, float to)
            => (msg, f) => Report(from + (to - from) * Math.Clamp(float.IsNaN(f) ? 0f : f, 0f, 1f), msg);

        /// <summary>A stage without measurable progress (external program, network): moving bar.</summary>
        public void Indeterminate(string? stage = null)
        {
            if (Volatile.Read(ref _ended) != 0) return;
            var form = MainForm.Instance;
            if (form == null) return;
            form.PostProgressIndeterminate(true);
            form.PostStatus(string.IsNullOrEmpty(stage) ? _title + "..." : _title + ": " + stage, "", "⏳");
        }

        /// <summary>Back to a measurable stage after <see cref="Indeterminate"/>.</summary>
        public void Determinate()
        {
            if (Volatile.Read(ref _ended) != 0) return;
            MainForm.Instance?.PostProgressIndeterminate(false);
        }

        /// <summary>Ends the operation: the bar is reset; an optional final status text.</summary>
        public void End(string? status = null, string icon = "✅")
        {
            if (Interlocked.Exchange(ref _ended, 1) != 0) return;
            var form = MainForm.Instance;
            if (form == null) return;
            // posted, so it lands after the throttled updates already on their way
            form.PostProgressIndeterminate(false);
            form.PostProgress(0);
            if (status != null) form.PostStatus(status, "", icon);
        }

        public void Dispose() => End();
    }
}
