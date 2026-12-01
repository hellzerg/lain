using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Lain {
    // Copies secrets to the clipboard so they stay out of Windows clipboard history / cloud sync,
    // and removes them again after a timeout - but only if the clipboard still holds what we put there.
    internal static class SecureClipboard {
        internal const int MinSeconds = 5;
        internal const int MaxSeconds = 600;

        [DllImport("user32.dll")]
        static extern uint GetClipboardSequenceNumber();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool OpenClipboard(IntPtr owner);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool EmptyClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CloseClipboard();

        static Timer _timer;
        static uint _sequence;
        static bool _owned;
        static bool _expiryScheduled;
        static bool _clearRequested;
        static DateTime _clearAtUtc;

        internal static event EventHandler StateChanged;

        internal static int ClampSeconds(int seconds)
        {
            return Math.Max(MinSeconds, Math.Min(MaxSeconds, seconds));
        }

        internal static bool AutoClear
        {
            get { return Options.CurrentOptions.ClearClipboard; }
        }

        internal static int Seconds
        {
            get { return ClampSeconds(Options.CurrentOptions.ClipboardSeconds); }
        }

        internal static bool CopySecret(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;

            DataObject data = new DataObject();
            data.SetData(DataFormats.UnicodeText, text);
            data.SetData(DataFormats.Text, text);
            data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream(new byte[] { 0, 0, 0, 0 }));
            data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
            data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));

            Clipboard.SetDataObject(data, false, 5, 100);

            // Confirm the clipboard still contains our payload and was not replaced during the read.
            // Ownership is tracked by sequence number, so we never clear content copied by another app.
            uint sequence = GetClipboardSequenceNumber();
            string current = Clipboard.GetText(TextDataFormat.UnicodeText);
            if (GetClipboardSequenceNumber() != sequence || !string.Equals(current, text, StringComparison.Ordinal))
            {
                ReleaseOwnership();
                return false;
            }

            _sequence = sequence;
            _owned = true;
            _clearRequested = false;
            _expiryScheduled = AutoClear;
            _clearAtUtc = _expiryScheduled ? DateTime.UtcNow.AddSeconds(Seconds) : DateTime.MinValue;

            if (_timer == null)
            {
                _timer = new Timer { Interval = 1000 };
                _timer.Tick += ClipboardTimer_Tick;
            }
            _timer.Stop();
            if (_expiryScheduled)
            {
                _timer.Interval = 1000;
                _timer.Start();
            }
            NotifyStateChanged();
            return true;
        }

        internal static bool TryGetAutoClearRemainingSeconds(out int remainingSeconds)
        {
            remainingSeconds = 0;
            if (!_owned || !_expiryScheduled) return false;

            if (GetClipboardSequenceNumber() != _sequence)
            {
                ReleaseOwnership();
                return false;
            }

            double remaining = (_clearAtUtc - DateTime.UtcNow).TotalSeconds;
            remainingSeconds = Math.Max(0, (int)Math.Ceiling(remaining));
            return true;
        }

        private static void ClipboardTimer_Tick(object sender, EventArgs e)
        {
            if (!_owned)
            {
                if (_timer != null) _timer.Stop();
                return;
            }

            if (GetClipboardSequenceNumber() != _sequence)
            {
                ReleaseOwnership();
                return;
            }

            if (_clearRequested || (_expiryScheduled && DateTime.UtcNow >= _clearAtUtc))
            {
                ClearIfOurs();
                return;
            }

            if (_expiryScheduled)
                NotifyStateChanged();
            else if (_timer != null)
                _timer.Stop();
        }

        private static void ReleaseOwnership()
        {
            _owned = false;
            _expiryScheduled = false;
            _clearRequested = false;
            _clearAtUtc = DateTime.MinValue;
            if (_timer != null) _timer.Stop();
            NotifyStateChanged();
        }

        private static void NotifyStateChanged()
        {
            EventHandler handler = StateChanged;
            if (handler == null) return;

            Delegate[] subscribers = handler.GetInvocationList();
            for (int i = 0; i < subscribers.Length; i++)
            {
                try { ((EventHandler)subscribers[i])(null, EventArgs.Empty); }
                catch (Exception ex) { Debug.WriteLine("[Lain.Clipboard] Could not update clipboard status: " + ex); }
            }
        }

        // Also called when the vault locks, regardless of the user-configured copy timeout.
        // Clear only when the clipboard sequence still matches the value Lain placed there.
        internal static void ClearIfOurs()
        {
            if (!_owned)
            {
                if (_timer != null) _timer.Stop();
                return;
            }

            _clearRequested = true;

            // OpenClipboard prevents another process replacing the data between the ownership
            // check and EmptyClipboard. Retry briefly if another process currently holds it.
            for (int attempt = 0; attempt < 5; attempt++)
            {
                bool opened = false;
                try
                {
                    opened = OpenClipboard(GetOwnerWindow());
                    if (opened)
                    {
                        if (GetClipboardSequenceNumber() != _sequence)
                        {
                            ReleaseOwnership();
                            return;
                        }

                        if (EmptyClipboard())
                        {
                            ReleaseOwnership();
                            return;
                        }
                    }
                }
                catch { }
                finally
                {
                    if (opened) CloseClipboard();
                }

                if (attempt < 4) System.Threading.Thread.Sleep(50);
            }

            // Keep ownership so a running message loop can retry after a transient clipboard lock.
            if (_timer == null)
            {
                _timer = new Timer();
                _timer.Tick += ClipboardTimer_Tick;
            }
            _timer.Stop();
            _timer.Interval = 500;
            _timer.Start();
            NotifyStateChanged();
        }

        static IntPtr GetOwnerWindow()
        {
            foreach (Form form in Application.OpenForms)
            {
                if (form != null && !form.IsDisposed && form.IsHandleCreated)
                    return form.Handle;
            }
            return IntPtr.Zero;
        }
    }
}
