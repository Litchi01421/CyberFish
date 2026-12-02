using System;
using System.Windows.Forms;
using CyberFish.Core;

namespace CyberFish.Native
{
    /// <summary>
    /// 一个不可见的顶层窗口，专门用来接收 WM_HOTKEY 和单实例广播消息。
    /// 刻意不做成 message-only 窗口 —— 那样收不到 HWND_BROADCAST。
    /// </summary>
    internal class MessageWindow : NativeWindow, IDisposable
    {
        public const int HotkeyToggle = 0x0DF1;
        public const int HotkeyFeed = 0x0DF2;

        private readonly uint _activateMessage;

        public event EventHandler ToggleRequested;
        public event EventHandler FeedRequested;
        public event EventHandler ActivateRequested;

        public MessageWindow()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = "CyberFish.Msg";
            cp.Style = 0;
            cp.ExStyle = 0x00000080; // WS_EX_TOOLWINDOW
            cp.X = -32000;
            cp.Y = -32000;
            cp.Width = 1;
            cp.Height = 1;
            CreateHandle(cp);

            _activateMessage = Win32.RegisterWindowMessage("CyberFish.Activate.v2");
        }

        public uint ActivateMessage
        {
            get { return _activateMessage; }
        }

        public bool RegisterHotkeys(int toggleMods, int toggleKey, int feedMods, int feedKey)
        {
            bool a = Win32.RegisterHotKey(Handle, HotkeyToggle, toggleMods, toggleKey);
            bool b = Win32.RegisterHotKey(Handle, HotkeyFeed, feedMods, feedKey);
            Log.Write("热键注册：显示/隐藏=" + a + "，投喂=" + b);
            return a || b;
        }

        public void UnregisterHotkeys()
        {
            Win32.UnregisterHotKey(Handle, HotkeyToggle);
            Win32.UnregisterHotKey(Handle, HotkeyFeed);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Win32.WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id == HotkeyToggle && ToggleRequested != null) ToggleRequested(this, EventArgs.Empty);
                else if (id == HotkeyFeed && FeedRequested != null) FeedRequested(this, EventArgs.Empty);
                return;
            }

            if (_activateMessage != 0 && (uint)m.Msg == _activateMessage)
            {
                if (ActivateRequested != null) ActivateRequested(this, EventArgs.Empty);
                return;
            }

            base.WndProc(ref m);
        }

        public void Dispose()
        {
            UnregisterHotkeys();
            if (Handle != IntPtr.Zero)
            {
                DestroyHandle();
            }
        }
    }
}
