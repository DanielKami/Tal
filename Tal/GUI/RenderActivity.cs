// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Application-wide input activity, used by the 3D views to skip frames while idle.

using System.Windows.Forms;

namespace Tal
{
    /// <summary>
    /// Records the time of the last mouse / keyboard message anywhere in the application
    /// (main window, docked and floating tool windows, modal dialogs run by WinForms).
    /// A change made through any control is triggered by such input, so the 3D views render
    /// at full rate for a short time after it and fall back to a slow heartbeat when idle.
    /// </summary>
    internal static class RenderActivity
    {
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_KEYUP = 0x0101;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_SYSKEYUP = 0x0105;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_LBUTTONUP = 0x0202;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_RBUTTONUP = 0x0205;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_MBUTTONUP = 0x0208;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const int WM_MOUSEHWHEEL = 0x020E;
        private const int WM_NCLBUTTONDOWN = 0x00A1;   // title bar / border drag (resize, float)
        private const int WM_NCLBUTTONUP = 0x00A2;

        private static bool _installed;

        /// <summary>Environment.TickCount64 of the last input message (0 = none yet).</summary>
        public static long LastInputTicks { get; private set; }

        /// <summary>Marks activity explicitly (e.g. after a programmatic change).</summary>
        public static void Touch() => LastInputTicks = Environment.TickCount64;

        /// <summary>Installs the message filter once. Must be called on the UI thread.</summary>
        public static void EnsureInstalled()
        {
            if (_installed) return;
            _installed = true;
            Application.AddMessageFilter(new Filter());
            Touch();
        }

        private sealed class Filter : IMessageFilter
        {
            public bool PreFilterMessage(ref Message m)
            {
                switch (m.Msg)
                {
                    case WM_KEYDOWN:
                    case WM_KEYUP:
                    case WM_SYSKEYDOWN:
                    case WM_SYSKEYUP:
                    case WM_MOUSEMOVE:
                    case WM_LBUTTONDOWN:
                    case WM_LBUTTONUP:
                    case WM_RBUTTONDOWN:
                    case WM_RBUTTONUP:
                    case WM_MBUTTONDOWN:
                    case WM_MBUTTONUP:
                    case WM_MOUSEWHEEL:
                    case WM_MOUSEHWHEEL:
                    case WM_NCLBUTTONDOWN:
                    case WM_NCLBUTTONUP:
                        LastInputTicks = Environment.TickCount64;
                        break;
                }
                return false;   // never consume the message
            }
        }
    }

    /// <summary>
    /// Frame skipping for the timer-driven 3D tool windows (Hirshfeld surface, crystal morphology,
    /// Wulff plot), with the rules of GameWindow.NeedsFrame: a tick renders only after input anywhere
    /// in the application during the last <see cref="ActiveWindowMs"/>, an explicit
    /// <see cref="Invalidate"/>, a VisualRevision / panel size / camera change — and in any case every
    /// <see cref="IdleHeartbeatMs"/>, so a change without any of these signals still appears within a
    /// quarter of a second. Until 3.7.6 these windows redrew every 33 ms even when nothing changed.
    /// </summary>
    internal sealed class FrameGate
    {
        public const int ActiveWindowMs = 600;
        public const int IdleHeartbeatMs = 250;

        private long _lastFrameTicks;
        private bool _forced = true;
        private int _lastRevision = int.MinValue;
        private int _lastWidth = -1, _lastHeight = -1;
        private int _lastCameraCounter = int.MinValue;

        /// <summary>Must be created on the UI thread (installs the input filter once).</summary>
        public FrameGate() => RenderActivity.EnsureInstalled();

        /// <summary>Requests a frame at the next tick (e.g. a background calculation finished).</summary>
        public void Invalidate() => _forced = true;

        public bool NeedsFrame(Control? panel, Tal.DrawMethods.Camera? camera = null)
        {
            long now = Environment.TickCount64;

            if (_forced) return true;
            if (now - _lastFrameTicks >= IdleHeartbeatMs) return true;
            if (now - RenderActivity.LastInputTicks < ActiveWindowMs) return true;
            if (Flags.Instance.VisualRevision != _lastRevision) return true;
            if (panel != null && (panel.Width != _lastWidth || panel.Height != _lastHeight)) return true;
            if (camera != null &&
                (camera.HasPendingRotation || camera.IsActivelyMoving || camera.ChangeCounter != _lastCameraCounter))
                return true;
            return false;
        }

        /// <summary>Remembers the state the last frame was drawn with.</summary>
        public void FrameDone(Control? panel, Tal.DrawMethods.Camera? camera = null)
        {
            _lastFrameTicks = Environment.TickCount64;
            _forced = false;
            _lastRevision = Flags.Instance.VisualRevision;
            if (panel != null)
            {
                _lastWidth = panel.Width;
                _lastHeight = panel.Height;
            }
            if (camera != null)
                _lastCameraCounter = camera.ChangeCounter;
        }
    }
}
