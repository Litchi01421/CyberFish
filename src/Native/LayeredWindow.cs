using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CyberFish.Core;

namespace CyberFish.Native
{
    /// <summary>
    /// 逐像素 alpha 的分层窗口基类。
    ///
    /// 三条都是实测踩出来的硬约束，改动前务必先读：
    ///  1. 绘制用独立画布（Format32bppPArgb），画完再把脏区域 memcpy 进 DIB。
    ///     直接把 DIB 当 GDI+ 绘制目标时，UpdateLayeredWindow 读到的内容不可靠（画面冻在第一帧）。
    ///  2. UpdateLayeredWindow 必须显式给 pptDst / psize / pptSrc；任一传 NULL 会导致图层空白。
    ///  3. 用 prcDirty 只提交脏矩形，避免整屏 blit（1080p 整屏约 5.5ms，400x300 只需 0.26ms）。
    /// </summary>
    internal class LayeredWindow : Form
    {
        [DllImport("msvcrt.dll", EntryPoint = "memcpy", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr MemCpy(IntPtr dest, IntPtr src, int count);

        private IntPtr _memDc = IntPtr.Zero;
        private IntPtr _hBitmap = IntPtr.Zero;
        private IntPtr _oldBitmap = IntPtr.Zero;
        private IntPtr _bits = IntPtr.Zero;

        private Bitmap _surface;
        private Graphics _graphics;
        private static readonly SolidBrush TransparentBrush = new SolidBrush(Color.FromArgb(0, 0, 0, 0));
        private int _surfaceW;
        private int _surfaceH;

        private Win32.UPDATELAYEREDWINDOWINFO _info;
        private IntPtr _blendPtr = IntPtr.Zero;
        private IntPtr _dirtyPtr = IntPtr.Zero;
        private IntPtr _dstPtr = IntPtr.Zero;
        private IntPtr _sizePtr = IntPtr.Zero;
        private IntPtr _srcPtr = IntPtr.Zero;
        private bool _infoReady;
        private int _failCount;

        private readonly bool _noActivate;
        private readonly bool _clickThrough;

        protected LayeredWindow(bool noActivate) : this(noActivate, false)
        {
        }

        /// <param name="noActivate">创建时不抢焦点（WS_EX_NOACTIVATE）。</param>
        /// <param name="clickThrough">整窗永久鼠标穿透（WS_EX_TRANSPARENT）：只用来显示，永不接收输入。</param>
        protected LayeredWindow(bool noActivate, bool clickThrough)
        {
            _noActivate = noActivate;
            _clickThrough = clickThrough;

            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            TopMost = true;
            MinimizeBox = false;
            MaximizeBox = false;
            ControlBox = false;
            Text = "CyberFish";

            SetStyle(ControlStyles.Opaque | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
            DoubleBuffered = false;
        }

        protected override bool ShowWithoutActivation
        {
            get { return _noActivate; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Win32.WS_EX_LAYERED | Win32.WS_EX_TOOLWINDOW;
                if (_noActivate)
                {
                    cp.ExStyle |= Win32.WS_EX_NOACTIVATE;
                }
                // 装饰窗口永久穿透：无论画了什么像素都不接收输入，点击直接落到下面的桌面/浏览器。
                if (_clickThrough)
                {
                    cp.ExStyle |= Win32.WS_EX_TRANSPARENT;
                }
                cp.Style &= ~0x00C00000; // WS_CAPTION
                cp.Style |= unchecked((int)0x80000000); // WS_POPUP
                return cp;
            }
        }

        protected Bitmap Surface
        {
            get { return _surface; }
        }

        protected Graphics G
        {
            get { return _graphics; }
        }

        protected int SurfaceWidth
        {
            get { return _surfaceW; }
        }

        protected int SurfaceHeight
        {
            get { return _surfaceH; }
        }

        protected void PlaceWindow(Rectangle bounds)
        {
            if (Bounds != bounds)
            {
                Bounds = bounds;
            }
            EnsureSurface(bounds.Width, bounds.Height);
        }

        private void EnsureSurface(int w, int h)
        {
            if (w <= 0 || h <= 0) return;
            if (_surface != null && _surfaceW == w && _surfaceH == h) return;

            ReleaseSurface();

            Win32.BITMAPINFOHEADER bmi = new Win32.BITMAPINFOHEADER();
            bmi.biSize = Marshal.SizeOf(typeof(Win32.BITMAPINFOHEADER));
            bmi.biWidth = w;
            bmi.biHeight = -h; // 自上而下
            bmi.biPlanes = 1;
            bmi.biBitCount = 32;
            bmi.biCompression = 0;

            _hBitmap = Win32.CreateDIBSection(IntPtr.Zero, ref bmi, Win32.DIB_RGB_COLORS,
                out _bits, IntPtr.Zero, 0);
            if (_hBitmap == IntPtr.Zero)
            {
                throw new InvalidOperationException("CreateDIBSection 失败，无法建立绘图表层。");
            }

            _memDc = Win32.CreateCompatibleDC(IntPtr.Zero);
            _oldBitmap = Win32.SelectObject(_memDc, _hBitmap);

            _surface = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            _graphics = Graphics.FromImage(_surface);
            _graphics.SmoothingMode = SmoothingMode.AntiAlias;
            _graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
            _graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            _graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
            _graphics.CompositingQuality = CompositingQuality.HighSpeed;

            _surfaceW = w;
            _surfaceH = h;

            if (!_infoReady)
            {
                Win32.BLENDFUNCTION bf = new Win32.BLENDFUNCTION();
                bf.BlendOp = Win32.AC_SRC_OVER;
                bf.BlendFlags = 0;
                bf.SourceConstantAlpha = 255;
                bf.AlphaFormat = Win32.AC_SRC_ALPHA;

                _blendPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Win32.BLENDFUNCTION)));
                Marshal.StructureToPtr(bf, _blendPtr, false);
                _dirtyPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Win32.RECT)));
                _dstPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Win32.POINT)));
                _sizePtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Win32.SIZE)));
                _srcPtr = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(Win32.POINT)));
                Marshal.StructureToPtr(new Win32.POINT(0, 0), _srcPtr, false);

                _info = new Win32.UPDATELAYEREDWINDOWINFO();
                _info.cbSize = Marshal.SizeOf(typeof(Win32.UPDATELAYEREDWINDOWINFO));
                _info.hdcDst = IntPtr.Zero;
                _info.pptDst = _dstPtr;
                _info.psize = _sizePtr;
                _info.pptSrc = _srcPtr;
                _info.crKey = 0;
                _info.pblend = _blendPtr;
                _info.dwFlags = Win32.ULW_ALPHA;
                _info.prcDirty = IntPtr.Zero;
                _infoReady = true;
            }

            _info.hdcSrc = _memDc;
        }

        /// <summary>把指定区域（表面坐标）拷进 DIB 并提交到屏幕。传空矩形表示整层。</summary>
        protected void Present(Rectangle dirty)
        {
            if (!_infoReady || _memDc == IntPtr.Zero || !IsHandleCreated || _surface == null) return;

            Rectangle region = dirty;
            if (region.Width <= 0 || region.Height <= 0)
            {
                region = new Rectangle(0, 0, _surfaceW, _surfaceH);
            }
            region.Intersect(new Rectangle(0, 0, _surfaceW, _surfaceH));
            if (region.Width <= 0 || region.Height <= 0) return;

            _graphics.Flush(FlushIntention.Sync);

            BitmapData bd = null;
            try
            {
                bd = _surface.LockBits(region, ImageLockMode.ReadOnly, PixelFormat.Format32bppPArgb);
                int rowBytes = region.Width * 4;
                int dstStride = _surfaceW * 4;
                for (int row = 0; row < region.Height; row++)
                {
                    IntPtr src = new IntPtr(bd.Scan0.ToInt64() + (long)row * bd.Stride);
                    IntPtr dst = new IntPtr(_bits.ToInt64()
                                            + (long)(region.Top + row) * dstStride
                                            + (long)region.Left * 4);
                    MemCpy(dst, src, rowBytes);
                }
            }
            catch (Exception ex)
            {
                Log.Write("[present] 拷贝失败 " + ex.Message);
                return;
            }
            finally
            {
                if (bd != null) _surface.UnlockBits(bd);
            }

            Win32.GdiFlush();

            PresentCore(region);
        }

        private void PresentCore(Rectangle region)
        {
            Win32.POINT dstPt = new Win32.POINT(Bounds.X, Bounds.Y);
            Marshal.StructureToPtr(dstPt, _dstPtr, false);
            Win32.SIZE sz = new Win32.SIZE();
            sz.cx = _surfaceW;
            sz.cy = _surfaceH;
            Marshal.StructureToPtr(sz, _sizePtr, false);

            if (region.Width == _surfaceW && region.Height == _surfaceH)
            {
                _info.prcDirty = IntPtr.Zero;
            }
            else
            {
                Win32.RECT r = new Win32.RECT(region.Left, region.Top, region.Right, region.Bottom);
                Marshal.StructureToPtr(r, _dirtyPtr, false);
                _info.prcDirty = _dirtyPtr;
            }

            bool ok = Win32.UpdateLayeredWindowIndirect(Handle, ref _info);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (_failCount < 3)
                {
                    _failCount++;
                    Log.Write("[present] ULW 失败 err=" + err + " region=" + region + " size=" + _surfaceW + "x" +
                              _surfaceH);
                }
            }
        }

        protected void PresentAll()
        {
            Present(new Rectangle(0, 0, _surfaceW, _surfaceH));
        }

        /// <summary>
        /// 一帧内的多个脏矩形合并成一次提交：ULW 是按次计费的固定开销，
        /// 每帧 6–9 次调用是曾经的主要 CPU 来源之一。并集编码进 prcDirty 仍然正确，
        /// 因为并集内所有像素都已经被本帧重画过（脏区之外保持上一帧内容）。
        /// </summary>
        protected void PresentMerged(List<Rectangle> rects)
        {
            if (rects == null || rects.Count == 0) return;
            Rectangle u = rects[0];
            for (int i = 1; i < rects.Count; i++)
            {
                u = Rectangle.Union(u, rects[i]);
            }
            Present(u);
        }

        /// <summary>用 SourceCopy 精确清零一小块区域（不波及区域外像素）。</summary>
        protected void ClearRegion(Rectangle region)
        {
            if (_graphics == null) return;
            region.Intersect(new Rectangle(0, 0, _surfaceW, _surfaceH));
            if (region.Width <= 0 || region.Height <= 0) return;

            CompositingMode old = _graphics.CompositingMode;
            _graphics.CompositingMode = CompositingMode.SourceCopy;
            _graphics.FillRectangle(TransparentBrush, region);
            _graphics.CompositingMode = old;
        }

        protected void ClearAll()
        {
            if (_graphics == null) return;
            CompositingMode old = _graphics.CompositingMode;
            _graphics.CompositingMode = CompositingMode.SourceCopy;
            _graphics.Clear(Color.FromArgb(0, 0, 0, 0));
            _graphics.CompositingMode = old;
        }

        private void ReleaseSurface()
        {
            if (_graphics != null)
            {
                _graphics.Dispose();
                _graphics = null;
            }
            if (_surface != null)
            {
                _surface.Dispose();
                _surface = null;
            }
            if (_memDc != IntPtr.Zero)
            {
                if (_oldBitmap != IntPtr.Zero) Win32.SelectObject(_memDc, _oldBitmap);
                Win32.DeleteDC(_memDc);
                _memDc = IntPtr.Zero;
                _oldBitmap = IntPtr.Zero;
            }
            if (_hBitmap != IntPtr.Zero)
            {
                Win32.DeleteObject(_hBitmap);
                _hBitmap = IntPtr.Zero;
            }
            _bits = IntPtr.Zero;
            _surfaceW = 0;
            _surfaceH = 0;
        }

        /// <summary>
        /// 返回某像素的 alpha（0..255）。用于自检证明"交互层只有可点实体才是不透明的"。
        /// 只给审计用，正常渲染路径不要调用（GetPixel 很慢）。
        /// </summary>
        internal int SurfaceAlphaAt(int x, int y)
        {
            if (_surface == null) return 0;
            if (x < 0 || y < 0 || x >= _surfaceW || y >= _surfaceH) return 0;
            return _surface.GetPixel(x, y).A;
        }

        /// <summary>
        /// 返回某像素的 ARGB（预乘前）。审计用：alpha>0 且 RGB 全为 0 的像素是
        /// "投喂拦截层"这类纯黑薄涂（真正会挡点击的死区来源）；RGB 有颜色说明是画出来的
        /// 图形（鱼身/菜单），属于合理命中目标。
        /// </summary>
        internal int SurfaceArgbAt(int x, int y)
        {
            if (_surface == null) return 0;
            if (x < 0 || y < 0 || x >= _surfaceW || y >= _surfaceH) return 0;
            return _surface.GetPixel(x, y).ToArgb();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        protected override void OnPaint(PaintEventArgs e)
        {
        }

        /// <summary>
        /// 窗口矩形内哪些位置算"窗口内容"。基础窗口默认整块都算；面板这类带圆角/留白的窗口
        /// 会覆盖它，让透明边缘穿透点击（否则透明边缘也会挡住桌面）。
        /// </summary>
        internal virtual bool HitTestContent(int screenX, int screenY)
        {
            return true;
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case Win32.WM_ERASEBKGND:
                    m.Result = new IntPtr(1);
                    return;
                case Win32.WM_MOUSEACTIVATE:
                    if (_noActivate)
                    {
                        m.Result = new IntPtr(Win32.MA_NOACTIVATE);
                        return;
                    }
                    break;
                case Win32.WM_NCHITTEST:
                    base.WndProc(ref m);
                    if (m.Result.ToInt32() != Win32.HTCLIENT) return;
                    {
                        int lp = m.LParam.ToInt32();
                        int x = (short)(lp & 0xFFFF);
                        int y = (short)((lp >> 16) & 0xFFFF);
                        if (!HitTestContent(x, y))
                        {
                            m.Result = new IntPtr(Win32.HTTRANSPARENT);
                        }
                    }
                    return;
            }
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ReleaseSurface();
                FreePtr(ref _blendPtr);
                FreePtr(ref _dirtyPtr);
                FreePtr(ref _dstPtr);
                FreePtr(ref _sizePtr);
                FreePtr(ref _srcPtr);
                _infoReady = false;
            }
            base.Dispose(disposing);
        }

        private static void FreePtr(ref IntPtr p)
        {
            if (p != IntPtr.Zero)
            {
                Marshal.FreeHGlobal(p);
                p = IntPtr.Zero;
            }
        }
    }
}
