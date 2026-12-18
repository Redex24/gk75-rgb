// GK75 RGB Studio — app nativa WinForms para el Skyloong GK75 Q2 ANSI (USB raw-HID / protocolo VIA).
// Compilar: csc /codepage:65001 /target:winexe /optimize+ /out:GK75-RGB.exe /win32icon:icon.ico GK75Studio.cs
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;

namespace GK75Studio
{
    // ======================= utilidades de dibujo =======================
    static class U
    {
        public static Color Rgb(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }
        public static Color Al(Color c, double a01) { return Color.FromArgb((int)Math.Round(Clamp01(a01) * 255), c.R, c.G, c.B); }
        public static Color Al8(Color c, int a) { return Color.FromArgb(a < 0 ? 0 : (a > 255 ? 255 : a), c.R, c.G, c.B); }
        public static Color Fade(Color c, double mul) { return Color.FromArgb((int)Math.Round(Clamp01(c.A / 255.0 * mul) * 255), c.R, c.G, c.B); }
        public static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }
        public static double Norm255(double v) { double m = v % 255.0; return m < 0 ? m + 255.0 : m; }

        static double Hue2Rgb(double p, double q, double t)
        {
            t = t - Math.Floor(t);
            if (t < 1.0 / 6) return p + (q - p) * 6 * t;
            if (t < 0.5) return q;
            if (t < 2.0 / 3) return p + (q - p) * (2.0 / 3 - t) * 6;
            return p;
        }
        public static Color Hsl(double h, double s, double l)
        {
            h = h - Math.Floor(h); s = Clamp01(s); l = Clamp01(l);
            if (s < 1e-6) { int g = (int)Math.Round(l * 255); return Color.FromArgb(255, g, g, g); }
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s;
            double p = 2 * l - q;
            return Color.FromArgb(255,
                (int)Math.Round(Hue2Rgb(p, q, h + 1.0 / 3) * 255),
                (int)Math.Round(Hue2Rgb(p, q, h) * 255),
                (int)Math.Round(Hue2Rgb(p, q, h - 1.0 / 3) * 255));
        }

        static readonly StringFormat Typo = MakeTypo();
        static StringFormat MakeTypo()
        {
            StringFormat f = new StringFormat(StringFormat.GenericTypographic);
            f.FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.MeasureTrailingSpaces;
            return f;
        }
        public static SizeF Size(Graphics g, string s, Font f) { return g.MeasureString(s, f, 4000, Typo); }
        public static void Text(Graphics g, string s, Font f, Color c, float x, float y)
        {
            using (SolidBrush b = new SolidBrush(c)) g.DrawString(s, f, b, x, y, Typo);
        }
        // align: 0 izquierda, 1 centro, 2 derecha; centrado vertical en el rect
        public static void TextIn(Graphics g, string s, Font f, Color c, RectangleF r, int align)
        {
            SizeF sz = Size(g, s, f);
            float x = align == 0 ? r.X : (align == 1 ? r.X + (r.Width - sz.Width) / 2f : r.Right - sz.Width);
            float y = r.Y + (r.Height - sz.Height) / 2f;
            Text(g, s, f, c, x, y);
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(rad * 2f, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static void FillRound(Graphics g, RectangleF r, float rad, Color c)
        {
            if (c.A == 0 || r.Width <= 0 || r.Height <= 0) return;
            using (GraphicsPath p = Round(r, rad)) using (SolidBrush b = new SolidBrush(c)) g.FillPath(b, p);
        }
        public static void FillRound(Graphics g, RectangleF r, float rad, Brush b)
        {
            if (r.Width <= 0 || r.Height <= 0) return;
            using (GraphicsPath p = Round(r, rad)) g.FillPath(b, p);
        }
        public static void DrawRound(Graphics g, RectangleF r, float rad, Color c, float w)
        {
            if (c.A == 0 || r.Width <= w || r.Height <= w) return;
            RectangleF rr = new RectangleF(r.X + w / 2f, r.Y + w / 2f, r.Width - w, r.Height - w);
            using (GraphicsPath p = Round(rr, Math.Max(0.1f, rad - w / 2f))) using (Pen pen = new Pen(c, w)) g.DrawPath(pen, p);
        }
        public static void FillEllipse(Graphics g, RectangleF r, Color c)
        {
            if (c.A == 0) return;
            using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, r);
        }
        public static RectangleF Inflate(RectangleF r, float d) { return new RectangleF(r.X - d, r.Y - d, r.Width + d * 2f, r.Height + d * 2f); }
        public static RectangleF Circle(float cx, float cy, float rad) { return new RectangleF(cx - rad, cy - rad, rad * 2f, rad * 2f); }

        public static LinearGradientBrush MultiGrad(RectangleF r, float angle, Color[] cols)
        {
            LinearGradientBrush b = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), cols[0], cols[cols.Length - 1], angle);
            ColorBlend cb = new ColorBlend(cols.Length);
            cb.Colors = cols;
            cb.Positions = new float[cols.Length];
            for (int i = 0; i < cols.Length; i++) cb.Positions[i] = i / (float)(cols.Length - 1);
            b.InterpolationColors = cb;
            return b;
        }
        public static void SoftEllipse(Graphics g, RectangleF r, Color center, Color edge)
        {
            using (GraphicsPath p = new GraphicsPath())
            {
                p.AddEllipse(r);
                using (PathGradientBrush b = new PathGradientBrush(p))
                {
                    b.CenterPoint = new PointF(r.X + r.Width / 2f, r.Y + r.Height / 2f);
                    b.CenterColor = center;
                    b.SurroundColors = new Color[] { edge };
                    g.FillPath(b, p);
                }
            }
        }
        // ángulo del anillo: inicio abajo-izquierda (135°), 270° en sentido horario, zona muerta abajo
        public static double RingT(double dx, double dy)
        {
            double a = Math.Atan2(dy, dx) * 180.0 / Math.PI;
            double m = ((a - 135.0) % 360.0 + 360.0) % 360.0;
            if (m <= 270.0) return m / 270.0;
            return m < 315.0 ? 1.0 : 0.0;
        }
    }

    // ======================= iconos vectoriales (viewBox 24) =======================
    static class Ico
    {
        static Pen P(Color c, float w, float u)
        {
            Pen p = new Pen(c, w * u);
            p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
            return p;
        }
        static PointF Pt(RectangleF b, float x, float y)
        {
            float u = b.Width / 24f;
            return new PointF(b.X + x * u, b.Y + y * u);
        }
        public static void Bulb(Graphics g, RectangleF b, Color c, float w)
        {
            float u = b.Width / 24f;
            using (Pen p = P(c, w, u))
            {
                g.DrawEllipse(p, b.X + 6.2f * u, b.Y + 3.4f * u, 11.6f * u, 11.6f * u);
                g.DrawLine(p, Pt(b, 9.4f, 14.9f), Pt(b, 9.4f, 17.6f));
                g.DrawLine(p, Pt(b, 14.6f, 14.9f), Pt(b, 14.6f, 17.6f));
                g.DrawLine(p, Pt(b, 9.4f, 17.6f), Pt(b, 14.6f, 17.6f));
                g.DrawLine(p, Pt(b, 10.3f, 20.8f), Pt(b, 13.7f, 20.8f));
            }
        }
        static void Star(Graphics g, Pen p, RectangleF b, float cx, float cy, float R, float r)
        {
            PointF[] pts = new PointF[8];
            for (int i = 0; i < 8; i++)
            {
                double ang = (-90 + i * 45) * Math.PI / 180.0;
                double rad = (i % 2 == 0) ? R : r;
                pts[i] = Pt(b, cx + (float)(Math.Cos(ang) * rad), cy + (float)(Math.Sin(ang) * rad));
            }
            g.DrawPolygon(p, pts);
        }
        public static void Sparkle(Graphics g, RectangleF b, Color c, float w)
        {
            float u = b.Width / 24f;
            using (Pen p = P(c, w, u))
            {
                Star(g, p, b, 11f, 11f, 8f, 2.4f);
                Star(g, p, b, 19f, 18.5f, 3.6f, 1.1f);
            }
        }
        public static void Layers(Graphics g, RectangleF b, Color c, float w)
        {
            float u = b.Width / 24f;
            using (Pen p = P(c, w, u))
            {
                g.DrawPolygon(p, new PointF[] { Pt(b, 12, 2.8f), Pt(b, 20.5f, 7.4f), Pt(b, 12, 12f), Pt(b, 3.5f, 7.4f) });
                g.DrawLines(p, new PointF[] { Pt(b, 3.5f, 12f), Pt(b, 12, 16.6f), Pt(b, 20.5f, 12f) });
                g.DrawLines(p, new PointF[] { Pt(b, 3.5f, 16.6f), Pt(b, 12, 21.2f), Pt(b, 20.5f, 16.6f) });
            }
        }
        public static void Info(Graphics g, RectangleF b, Color c, float w)
        {
            float u = b.Width / 24f;
            using (Pen p = P(c, w, u))
            {
                g.DrawEllipse(p, b.X + 3f * u, b.Y + 3f * u, 18f * u, 18f * u);
                g.DrawLine(p, Pt(b, 12f, 11.2f), Pt(b, 12f, 16.4f));
            }
            using (SolidBrush br = new SolidBrush(c)) g.FillEllipse(br, b.X + 10.9f * u, b.Y + 7.1f * u, 2.2f * u, 2.2f * u);
        }
        public static void Power(Graphics g, RectangleF b, Color c, float w)
        {
            float u = b.Width / 24f;
            using (Pen p = P(c, w, u))
            {
                g.DrawArc(p, b.X + 4.6f * u, b.Y + 5.6f * u, 14.8f * u, 14.8f * u, -58f, 296f);
                g.DrawLine(p, Pt(b, 12f, 2.6f), Pt(b, 12f, 11.4f));
            }
        }
        public static void Chevron(Graphics g, RectangleF b, Color c, float w, bool left)
        {
            float u = b.Width / 24f;
            using (Pen p = P(c, w, u))
            {
                if (left) g.DrawLines(p, new PointF[] { Pt(b, 14.5f, 5.5f), Pt(b, 8.5f, 12f), Pt(b, 14.5f, 18.5f) });
                else g.DrawLines(p, new PointF[] { Pt(b, 9.5f, 5.5f), Pt(b, 15.5f, 12f), Pt(b, 9.5f, 18.5f) });
            }
        }
        public static void Sun(Graphics g, RectangleF b, Color c, float w)
        {
            float u = b.Width / 24f;
            using (Pen p = P(c, w, u))
            {
                g.DrawEllipse(p, b.X + 8f * u, b.Y + 8f * u, 8f * u, 8f * u);
                for (int i = 0; i < 8; i++)
                {
                    double a = i * Math.PI / 4.0;
                    float x1 = 12f + (float)Math.Cos(a) * 6.4f, y1 = 12f + (float)Math.Sin(a) * 6.4f;
                    float x2 = 12f + (float)Math.Cos(a) * 9f, y2 = 12f + (float)Math.Sin(a) * 9f;
                    g.DrawLine(p, Pt(b, x1, y1), Pt(b, x2, y2));
                }
            }
        }
        public static void Moon(Graphics g, RectangleF b, Color c, float w)
        {
            float u = b.Width / 24f;
            using (GraphicsPath p = new GraphicsPath(FillMode.Alternate))
            {
                p.AddEllipse(b.X + 3.6f * u, b.Y + 2.6f * u, 15.5f * u, 15.5f * u);
                p.AddEllipse(b.X + 9.6f * u, b.Y + 1.4f * u, 13.2f * u, 13.2f * u);
                using (SolidBrush br = new SolidBrush(c)) g.FillPath(br, p);
            }
        }
        public static void Minus(Graphics g, RectangleF b, Color c, float w)
        {
            float u = b.Width / 24f;
            using (Pen p = P(c, w, u)) g.DrawLine(p, Pt(b, 6f, 12f), Pt(b, 18f, 12f));
        }
        public static void Cross(Graphics g, RectangleF b, Color c, float w)
        {
            float u = b.Width / 24f;
            using (Pen p = P(c, w, u))
            {
                g.DrawLine(p, Pt(b, 6.5f, 6.5f), Pt(b, 17.5f, 17.5f));
                g.DrawLine(p, Pt(b, 17.5f, 6.5f), Pt(b, 6.5f, 17.5f));
            }
        }
    }

    // ======================= protocolo VIA raw-HID (nativo) =======================
    class KeyboardState
    {
        public byte Brightness, Effect, Speed, Hue, Saturation;
    }

    class ViaHid
    {
        const ushort VENDOR_ID = 0x1EA7, PRODUCT_ID = 0x6077;
        const ushort VIA_USAGE_PAGE = 0xFF60, VIA_USAGE = 0x0061;
        const byte CMD_SET = 0x07, CMD_GET = 0x08, CMD_SAVE = 0x09, CH = 0x03;

        SafeFileHandle _handle;
        FileStream _stream;
        int _reportLength = 33;
        readonly object _io = new object();
        public bool Connected { get; private set; }

        public bool Connect()
        {
            Disconnect();
            Guid hidGuid;
            HidD_GetHidGuid(out hidGuid);
            IntPtr set = SetupDiGetClassDevs(ref hidGuid, IntPtr.Zero, IntPtr.Zero, DIGCF_PRESENT | DIGCF_DEVICEINTERFACE);
            if (set == IntPtr.Zero || set.ToInt64() == -1) return false;
            try
            {
                uint index = 0;
                SP_DEVICE_INTERFACE_DATA ifd = new SP_DEVICE_INTERFACE_DATA();
                ifd.cbSize = Marshal.SizeOf(typeof(SP_DEVICE_INTERFACE_DATA));
                while (SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref hidGuid, index, ref ifd))
                {
                    index++;
                    uint req = 0;
                    SetupDiGetDeviceInterfaceDetail(set, ref ifd, IntPtr.Zero, 0, out req, IntPtr.Zero);
                    if (req == 0) continue;
                    IntPtr buf = Marshal.AllocHGlobal((int)req);
                    try
                    {
                        Marshal.WriteInt32(buf, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref ifd, buf, req, out req, IntPtr.Zero)) continue;
                        string path = Marshal.PtrToStringAuto(IntPtr.Add(buf, 4));
                        if (string.IsNullOrEmpty(path)) continue;

                        SafeFileHandle h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE,
                            IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
                        if (h.IsInvalid) { h.Dispose(); continue; }
                        HIDD_ATTRIBUTES at = new HIDD_ATTRIBUTES();
                        at.Size = Marshal.SizeOf(typeof(HIDD_ATTRIBUTES));
                        bool ours = HidD_GetAttributes(h, ref at) && at.VendorID == VENDOR_ID && at.ProductID == PRODUCT_ID;
                        if (ours)
                        {
                            IntPtr pp;
                            if (HidD_GetPreparsedData(h, out pp))
                            {
                                try
                                {
                                    HIDP_CAPS caps;
                                    if (HidP_GetCaps(pp, out caps) == HIDP_STATUS_SUCCESS && caps.UsagePage == VIA_USAGE_PAGE && caps.Usage == VIA_USAGE)
                                    {
                                        _reportLength = Math.Max((int)caps.OutputReportByteLength, 33);
                                        _handle = h;
                                        _stream = new FileStream(_handle, FileAccess.ReadWrite, _reportLength, true);
                                        Connected = true;
                                        return true;
                                    }
                                }
                                finally { HidD_FreePreparsedData(pp); }
                            }
                        }
                        h.Dispose();
                    }
                    finally { Marshal.FreeHGlobal(buf); }
                }
            }
            catch { Disconnect(); return false; }
            finally { SetupDiDestroyDeviceInfoList(set); }
            return false;
        }

        public void Disconnect()
        {
            Connected = false;
            lock (_io)
            {
                if (_stream != null) { try { _stream.Dispose(); } catch { } _stream = null; }
                if (_handle != null) { try { _handle.Dispose(); } catch { } _handle = null; }
            }
        }

        byte[] SendPacket(params byte[] payload)
        {
            if (!Connected || _stream == null) return null;
            lock (_io)
            {
                try
                {
                    byte[] outBuf = new byte[_reportLength];
                    outBuf[0] = 0x00; // report ID en Windows
                    Array.Copy(payload, 0, outBuf, 1, Math.Min(payload.Length, _reportLength - 1));
                    _stream.Write(outBuf, 0, outBuf.Length);
                    _stream.Flush();
                    byte[] inBuf = new byte[_reportLength];
                    System.Threading.Tasks.Task<int> rt = _stream.ReadAsync(inBuf, 0, inBuf.Length);
                    if (rt.Wait(200) && rt.Result > 0) return inBuf;
                    Connected = false; // sin eco: se trata como enlace caído y la app reconecta
                    return null;
                }
                catch
                {
                    Connected = false;
                    return null;
                }
            }
        }

        public bool Set(byte valueId, byte[] data)
        {
            byte[] p = new byte[3 + data.Length];
            p[0] = CMD_SET; p[1] = CH; p[2] = valueId;
            Array.Copy(data, 0, p, 3, data.Length);
            return SendPacket(p) != null;
        }

        public byte[] Get(byte valueId)
        {
            byte[] r = SendPacket(CMD_GET, CH, valueId);
            if (r == null || r.Length < 6) return null;
            if (r[0] == 0x00 && r[1] == CMD_GET)
            {
                byte[] res = new byte[r.Length - 4];
                Array.Copy(r, 4, res, 0, res.Length);
                return res;
            }
            if (r[0] == CMD_GET)
            {
                byte[] res = new byte[r.Length - 3];
                Array.Copy(r, 3, res, 0, res.Length);
                return res;
            }
            return null;
        }

        public bool SaveEeprom() { return SendPacket(CMD_SAVE, CH) != null; }

        public bool Ping()
        {
            byte[] b = Get(1);
            return b != null && b.Length > 0;
        }

        public KeyboardState ConnectAndRead()
        {
            if (!Connect()) return null;
            byte[] b = Get(1), e = Get(2), s = Get(3), c = Get(4);
            if (b == null || e == null || s == null || c == null || c.Length < 2) { Disconnect(); return null; }
            KeyboardState st = new KeyboardState();
            st.Brightness = b[0]; st.Effect = e[0]; st.Speed = s[0]; st.Hue = c[0]; st.Saturation = c[1];
            return st;
        }

        #region Interop
        const uint DIGCF_PRESENT = 0x2, DIGCF_DEVICEINTERFACE = 0x10, GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
        const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;
        const int HIDP_STATUS_SUCCESS = 0x00110000;

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVICE_INTERFACE_DATA { public int cbSize; public Guid InterfaceClassGuid; public int Flags; public IntPtr Reserved; }
        [StructLayout(LayoutKind.Sequential)]
        struct HIDD_ATTRIBUTES { public int Size; public ushort VendorID; public ushort ProductID; public ushort VersionNumber; }
        [StructLayout(LayoutKind.Sequential)]
        struct HIDP_CAPS
        {
            public ushort Usage, UsagePage, InputReportByteLength, OutputReportByteLength, FeatureReportByteLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 17)] public ushort[] Reserved;
            public ushort NumberLinkCollectionNodes, NumberInputButtonCaps, NumberInputValueCaps, NumberInputDataIndices,
                NumberOutputButtonCaps, NumberOutputValueCaps, NumberOutputDataIndices,
                NumberFeatureButtonCaps, NumberFeatureValueCaps, NumberFeatureDataIndices;
        }
        [DllImport("hid.dll")] static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("hid.dll")] static extern bool HidD_GetAttributes(SafeFileHandle h, ref HIDD_ATTRIBUTES a);
        [DllImport("hid.dll")] static extern bool HidD_GetPreparsedData(SafeFileHandle h, out IntPtr pp);
        [DllImport("hid.dll")] static extern bool HidD_FreePreparsedData(IntPtr pp);
        [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr pp, out HIDP_CAPS c);
        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)] static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr p, uint f);
        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)] static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, uint i, ref SP_DEVICE_INTERFACE_DATA data);
        [DllImport("setupapi.dll", CharSet = CharSet.Auto, SetLastError = true)] static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref SP_DEVICE_INTERFACE_DATA d, IntPtr data, uint size, out uint req, IntPtr info);
        [DllImport("setupapi.dll", SetLastError = true)] static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)] static extern SafeFileHandle CreateFile(string n, uint acc, uint share, IntPtr sa, uint disp, uint flags, IntPtr tmpl);
        #endregion
    }

    class HidService
    {
        public readonly ViaHid H = new ViaHid();
        readonly BlockingCollection<Action> q = new BlockingCollection<Action>();
        readonly Thread thread;
        public HidService()
        {
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Start();
        }
        void Loop()
        {
            foreach (Action a in q.GetConsumingEnumerable())
            {
                try { a(); } catch { }
            }
        }
        public void Post(Action a) { try { q.Add(a); } catch { } }
        public void Shutdown() { try { q.CompleteAdding(); } catch { } try { thread.Join(700); } catch { } }
    }

    // ======================= datos del teclado =======================
    class KeyDef
    {
        public float X, W; public string L;
        public KeyDef(float x, float w, string l) { X = x; W = w; L = l; }
    }
    class SceneDef
    {
        public string Name, Sub; public int E, H = -1, S = 255, B = -1, Sp = -1;
        public SceneDef(string n, string sub, int e) { Name = n; Sub = sub; E = e; }
        public SceneDef Set(int h, int s, int b) { H = h; S = s; B = b; return this; }
        public SceneDef Speed(int sp) { Sp = sp; return this; }
    }
    static class Data
    {
        public const float KB_W = 16.6f, KB_H = 6.3f;
        public const float KNOB_X = 15.28f, KNOB_Y = 0.06f, KNOB_W = 0.94f;

        public static readonly string[] EFFECTS = {
            "Apagado", "Color sólido", "Respiración", "Banda espiral", "Ciclo total", "Ciclo izq./der.",
            "Ciclo arriba/abajo", "Ciclo dentro/fuera", "Ciclo dual", "Chevron arcoíris", "Molino de viento",
            "Espiral", "Doble faro", "Gotas de lluvia", "Lluvia jellybean", "Lluvia de píxeles", "Mapa de calor",
            "Lluvia digital", "Reactivo simple", "Reactivo ancho", "Reactivo nexo", "Salpicaduras", "Salpicadura sólida"
        };
        static readonly HashSet<int> FieldSet = new HashSet<int> { 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 21, 22 };
        public static bool IsField(int e) { return FieldSet.Contains(e); }
        public static bool NoColor(int e) { return e == 0 || e == 14 || e == 17; }
        public static bool NoSpeed(int e) { return e == 0; }

        // [hue, sat] QMK 0-255
        public static readonly int[][] SWATCHES = {
            new int[] { 0, 0 }, new int[] { 0, 255 }, new int[] { 21, 255 }, new int[] { 42, 255 }, new int[] { 85, 255 },
            new int[] { 127, 255 }, new int[] { 170, 255 }, new int[] { 198, 255 }, new int[] { 233, 255 }
        };
        public static readonly SceneDef[] SCENES = {
            new SceneDef("Apagado", "Todo off", 0),
            new SceneDef("Blanco estudio", "Sólido · 92%", 1).Set(0, 0, 235),
            new SceneDef("Azul noche", "Respiración", 2).Set(168, 245, 170),
            new SceneDef("Atardecer", "Respiración cálida", 2).Set(12, 240, 195),
            new SceneDef("Arcoíris", "Chevron en movimiento", 9).Set(198, 255, 235),
            new SceneDef("Matrix", "Lluvia digital", 17).Set(88, 255, 215),
            new SceneDef("Fuego", "Gotas de lluvia", 13).Set(6, 255, 205),
            new SceneDef("Néon púrpura", "Reactivo nexo", 20).Set(198, 255, 185),
            new SceneDef("Marea cian", "Ciclo izq./der.", 5).Set(127, 255, 220).Speed(150)
        };

        static KeyDef K(float x, float w, string l) { return new KeyDef(x, w, l); }
        public static readonly KeyDef[][] KB_ROWS = {
            new KeyDef[] { K(0,1,"Esc"), K(2,1,"F1"), K(3,1,"F2"), K(4,1,"F3"), K(5,1,"F4"), K(6.5f,1,"F5"), K(7.5f,1,"F6"), K(8.5f,1,"F7"), K(9.5f,1,"F8"), K(11,1,"F9"), K(12,1,"F10"), K(13,1,"F11"), K(14,1,"F12") },
            new KeyDef[] { K(0,1,"`"), K(1,1,"1"), K(2,1,"2"), K(3,1,"3"), K(4,1,"4"), K(5,1,"5"), K(6,1,"6"), K(7,1,"7"), K(8,1,"8"), K(9,1,"9"), K(10,1,"0"), K(11,1,"-"), K(12,1,"="), K(13,2,"Bksp") },
            new KeyDef[] { K(0,1.5f,"Tab"), K(1.5f,1,"Q"), K(2.5f,1,"W"), K(3.5f,1,"E"), K(4.5f,1,"R"), K(5.5f,1,"T"), K(6.5f,1,"Y"), K(7.5f,1,"U"), K(8.5f,1,"I"), K(9.5f,1,"O"), K(10.5f,1,"P"), K(11.5f,1,"["), K(12.5f,1,"]"), K(13.5f,1.5f,"\\") },
            new KeyDef[] { K(0,1.75f,"Caps"), K(1.75f,1,"A"), K(2.75f,1,"S"), K(3.75f,1,"D"), K(4.75f,1,"F"), K(5.75f,1,"G"), K(6.75f,1,"H"), K(7.75f,1,"J"), K(8.75f,1,"K"), K(9.75f,1,"L"), K(10.75f,1,";"), K(11.75f,1,"'"), K(12.75f,2.25f,"Enter") },
            new KeyDef[] { K(0,2.25f,"Shift"), K(2.25f,1,"Z"), K(3.25f,1,"X"), K(4.25f,1,"C"), K(5.25f,1,"V"), K(6.25f,1,"B"), K(7.25f,1,"N"), K(8.25f,1,"M"), K(9.25f,1,","), K(10.25f,1,"."), K(11.25f,1,"/"), K(12.25f,1.75f,"Shift"), K(14.25f,1,"\u2191") },
            new KeyDef[] { K(0,1.25f,"Ctrl"), K(1.25f,1.25f,"Win"), K(2.5f,1.25f,"Alt"), K(3.75f,6.25f,""), K(10,1,"Alt"), K(11,1,"FN"), K(12.25f,1,"\u2190"), K(13.25f,1,"\u2193"), K(14.25f,1,"\u2192") }
        };
    }

    class ThemeDef
    {
        public bool Light;
        public Color BgTop, BgBot, Text, Dim, Line, Cap1, Cap2, CapLine, Glass, Glass2, Vignette;
        public static ThemeDef Dark()
        {
            ThemeDef t = new ThemeDef();
            t.Light = false;
            t.BgTop = U.Rgb(0x111119); t.BgBot = U.Rgb(0x08080c);
            t.Text = U.Rgb(0xececf1); t.Dim = U.Rgb(0x9b9ba6);
            t.Line = Color.FromArgb(24, 255, 255, 255);
            t.Cap1 = U.Rgb(0x26262e); t.Cap2 = U.Rgb(0x1a1a21);
            t.CapLine = Color.FromArgb(16, 255, 255, 255);
            t.Glass = Color.FromArgb(14, 255, 255, 255);
            t.Glass2 = Color.FromArgb(22, 255, 255, 255);
            t.Vignette = Color.FromArgb(120, 0, 0, 0);
            return t;
        }
        public static ThemeDef LightT()
        {
            ThemeDef t = new ThemeDef();
            t.Light = true;
            t.BgTop = U.Rgb(0xf4f1eb); t.BgBot = U.Rgb(0xe5e1d9);
            t.Text = U.Rgb(0x26252d); t.Dim = U.Rgb(0x6f6e78);
            t.Line = Color.FromArgb(28, 30, 30, 45);
            t.Cap1 = U.Rgb(0xe9e7e2); t.Cap2 = U.Rgb(0xd9d6cf);
            t.CapLine = Color.FromArgb(22, 0, 0, 0);
            t.Glass = Color.FromArgb(140, 255, 255, 255);
            t.Glass2 = Color.FromArgb(195, 255, 255, 255);
            t.Vignette = Color.FromArgb(55, 120, 110, 95);
            return t;
        }
    }

    // ======================= ventana principal =======================
    class MainForm : Form
    {
        const int W = 1120, H = 730;
        const int K_RAIL = 1, K_THEME = 2, K_CONNECT = 3, K_MIN = 4, K_CLOSE = 5, K_RING = 6, K_HUE = 7, K_SAT = 8, K_SPEED = 9,
            K_SWATCH = 10, K_CHIP = 11, K_SCENE = 12, K_POWER = 13, K_PREV = 14, K_NEXT = 15;

        class Hot { public RectangleF R; public int Kind, Arg; }

        readonly HidService svc = new HidService();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly List<Hot> hots = new List<Hot>();
        readonly System.Windows.Forms.Timer uiTimer = new System.Windows.Forms.Timer(), hbTimer = new System.Windows.Forms.Timer();
        Graphics mg;
        Bitmap bg;
        ThemeDef T = ThemeDef.Dark();
        bool lightTheme;

        bool connected, connecting, dirty;
        long dirtyAt;
        int effect = 1, brightness = 200, speed = 128, hue = 198, sat = 255, lastEffect = 1;
        int statusKind, viewIdx;
        string statusText = "Buscando teclado…";
        double phaseShift, breathMul = 1.0;
        string toastMsg; bool toastErr; long toastUntil;

        Font fTitle, fH2, fBig, fSmall, fTiny, fKey, fChip, fChipNum, fScName, fScSub, fPill, fBtn, fH3, fBody;
        int hovKind, hovArg, pressKind, pressArg, dragKind;

        // geometría (BuildLayout)
        readonly RectangleF railR = new RectangleF(14, 14, 70, 702);
        readonly RectangleF topR = new RectangleF(98, 14, 1008, 58);
        readonly RectangleF area = new RectangleF(98, 86, 1008, 570);
        RectangleF footR, btnMin, btnClose, btnTheme, btnConnect, pillR;
        readonly RectangleF[] railRects = new RectangleF[4];
        string connectText = "Conectar";
        RectangleF prevCard, ringCard, colorCard, speedCard, kbRect;
        PointF ringC; float ringR;
        RectangleF trackHue, trackSat, trackSpeed;
        RectangleF[] swRects = new RectangleF[Data.SWATCHES.Length];
        RectangleF effCard; RectangleF[] chipRects = new RectangleF[Data.EFFECTS.Length];
        RectangleF scCard; RectangleF[] sceneRects = new RectangleF[Data.SCENES.Length];

        [DllImport("user32.dll")] static extern bool ReleaseCapture();
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);

        public MainForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ClientSize = new Size(W, H);
            StartPosition = FormStartPosition.CenterScreen;
            Text = "GK75 RGB Studio";
            BackColor = Color.FromArgb(13, 13, 18);
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            mg = Graphics.FromImage(new Bitmap(1, 1));
            fTitle = F(15.5f, FontStyle.Bold); fH2 = F(9.5f, FontStyle.Bold); fBig = F(32f, FontStyle.Bold);
            fSmall = F(11f, FontStyle.Regular); fTiny = F(9.5f, FontStyle.Regular); fKey = F(7.5f, FontStyle.Bold);
            fChip = F(12.5f, FontStyle.Regular); fChipNum = F(10.5f, FontStyle.Bold); fScName = F(13f, FontStyle.Bold);
            fScSub = F(11f, FontStyle.Regular); fPill = F(11.5f, FontStyle.Regular); fBtn = F(12f, FontStyle.Bold);
            fH3 = F(14f, FontStyle.Bold); fBody = F(12.5f, FontStyle.Regular);

            LoadTheme();
            RebuildBg();

            uiTimer.Interval = 33;
            uiTimer.Tick += delegate { OnTick(); };
            hbTimer.Interval = 2400;
            hbTimer.Tick += delegate { OnHeartbeat(); };
            Shown += delegate { uiTimer.Start(); hbTimer.Start(); TryConnect(true); };
            FormClosing += delegate { Shutdown(); };
        }

        static Font F(float px, FontStyle st) { return new Font("Segoe UI", px, st, GraphicsUnit.Pixel); }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            try { int pref = 2; DwmSetWindowAttribute(Handle, 33, ref pref, 4); } catch { }
        }
        protected override void OnPaintBackground(PaintEventArgs e) { }

        // ---------- estado / ajustes ----------
        string SettingsPath
        {
            get
            {
                string d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GK75Studio");
                return Path.Combine(d, "settings.ini");
            }
        }
        void LoadTheme()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string[] ls = File.ReadAllLines(SettingsPath);
                    foreach (string l in ls) if (l.Trim() == "theme=light") lightTheme = true;
                }
            }
            catch { }
            T = lightTheme ? ThemeDef.LightT() : ThemeDef.Dark();
        }
        void SaveTheme()
        {
            try
            {
                string p = SettingsPath;
                Directory.CreateDirectory(Path.GetDirectoryName(p));
                File.WriteAllText(p, "theme=" + (lightTheme ? "light" : "dark") + Environment.NewLine);
            }
            catch { }
        }
        void RebuildBg()
        {
            if (bg != null) bg.Dispose();
            bg = new Bitmap(W, H);
            using (Graphics g = Graphics.FromImage(bg))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (LinearGradientBrush b = new LinearGradientBrush(new Rectangle(0, 0, W, H), T.BgTop, T.BgBot, 90f))
                    g.FillRectangle(b, 0, 0, W, H);
                RectangleF vr = new RectangleF(-W * 0.15f, -H * 0.22f, W * 1.3f, H * 1.44f);
                U.SoftEllipse(g, vr, Color.FromArgb(0, T.Vignette), T.Vignette);
            }
        }

        Color Accent { get { return U.Hsl(Hue01(hue), Math.Max(0.35, sat / 255.0), 0.58); } }
        static double Hue01(int q) { return ((q % 255) + 255) % 255 / 255.0; }
        float MeasW(string s, Font f) { return U.Size(mg, s, f).Width; }
        void Ui(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { if (InvokeRequired) BeginInvoke(a); else a(); } catch { }
        }
        void SetStatus(int kind, string text) { statusKind = kind; statusText = text; Invalidate(); }
        void Toast(string msg, bool err) { toastMsg = msg; toastErr = err; toastUntil = clock.ElapsedMilliseconds + 4500; Invalidate(); }

        // ---------- conexión ----------
        void TryConnect(bool announce)
        {
            if (connecting || connected) return;
            connecting = true;
            if (announce && statusKind != 0) { statusKind = 0; statusText = "Buscando teclado…"; Invalidate(); }
            svc.Post(delegate
            {
                KeyboardState st = svc.H.ConnectAndRead();
                Ui(delegate
                {
                    connecting = false;
                    if (st != null)
                    {
                        connected = true;
                        brightness = st.Brightness;
                        effect = st.Effect <= 22 ? st.Effect : 1;
                        speed = st.Speed; hue = st.Hue; sat = st.Saturation;
                        if (effect != 0) lastEffect = effect; else if (lastEffect == 0) lastEffect = 1;
                        SetStatus(1, "Conectado · GK75 Q2");
                        Toast("Teclado conectado.", false);
                    }
                    else if (announce) SetStatus(2, "Desconectado");
                    Invalidate();
                });
            });
        }
        void OnConnectButton()
        {
            if (connected)
            {
                connected = false; dirty = false;
                svc.Post(delegate { svc.H.Disconnect(); });
                SetStatus(2, "Desconectado");
            }
            else TryConnect(true);
            Invalidate();
        }
        void LinkLost()
        {
            if (!connected) return;
            connected = false; dirty = false;
            svc.Post(delegate { svc.H.Disconnect(); });
            SetStatus(2, "Teclado desconectado");
            Toast("Teclado desconectado.", true);
            Invalidate();
        }
        void OnHeartbeat()
        {
            if (connected) svc.Post(delegate { if (!svc.H.Ping()) Ui(LinkLost); });
            else if (!connecting) TryConnect(false);
        }
        void OnTick()
        {
            long now = clock.ElapsedMilliseconds;
            bool paint = false;
            if (connected && (effect == 2 || Data.IsField(effect)))
            {
                if (effect == 2)
                {
                    double pulse = 0.5 + 0.5 * Math.Sin(now * 0.001 * (0.6 + speed / 255.0 * 3.2));
                    breathMul = 0.18 + 0.82 * pulse;
                }
                else phaseShift = (phaseShift + 0.30 + speed / 255.0 * 3.4) % 255.0;
                paint = true;
            }
            if (dirty && connected && now - dirtyAt > 900)
            {
                dirty = false;
                svc.Post(delegate { if (!svc.H.SaveEeprom()) Ui(LinkLost); });
            }
            if (toastUntil != 0 && now > toastUntil) { toastUntil = 0; paint = true; }
            if (paint) Invalidate();
        }
        void Shutdown()
        {
            uiTimer.Stop(); hbTimer.Stop();
            bool save = connected && dirty;
            svc.Post(delegate { if (save) svc.H.SaveEeprom(); svc.H.Disconnect(); });
            svc.Shutdown();
        }
        void Touch() { dirty = true; dirtyAt = clock.ElapsedMilliseconds; }
        void SendSet(byte id, params byte[] vals)
        {
            if (!connected) { Invalidate(); return; }
            byte fid = id; byte[] fv = vals;
            svc.Post(delegate { if (svc.H.Set(fid, fv)) Ui(Touch); else Ui(LinkLost); });
            Invalidate();
        }
        void SetEffect(int e) { effect = e; if (e != 0) lastEffect = e; SendSet(2, (byte)e); }
        void SetBrightness(int b) { brightness = Math.Max(0, Math.Min(255, b)); SendSet(1, (byte)brightness); }
        void SetSpeed(int s) { speed = Math.Max(0, Math.Min(255, s)); SendSet(3, (byte)speed); }
        void SetColor(int h, int s)
        {
            hue = Math.Max(0, Math.Min(255, h)); sat = Math.Max(0, Math.Min(255, s));
            SendSet(4, (byte)hue, (byte)sat);
        }
        void ApplyScene(int i)
        {
            SceneDef s = Data.SCENES[i];
            SetEffect(s.E);
            if (s.H >= 0) SetColor(s.H, s.S >= 0 ? s.S : sat);
            if (s.B >= 0) SetBrightness(s.B);
            if (s.Sp >= 0) SetSpeed(s.Sp);
        }

        // ---------- geometría / zonas clicables ----------
        void AddHot(RectangleF r, int kind, int arg)
        {
            Hot h = new Hot(); h.R = r; h.Kind = kind; h.Arg = arg; hots.Add(h);
        }
        Hot HitAt(PointF p)
        {
            for (int i = hots.Count - 1; i >= 0; i--)
                if (hots[i].R.Contains(p)) return hots[i];
            return null;
        }
        void BuildLayout()
        {
            hots.Clear();
            int i;
            for (i = 0; i < 4; i++) { railRects[i] = new RectangleF(27, 76 + i * 54, 44, 44); AddHot(railRects[i], K_RAIL, i); }

            btnClose = new RectangleF(topR.Right - 12 - 30, topR.Y + 14, 30, 30);
            btnMin = new RectangleF(btnClose.X - 34, topR.Y + 14, 30, 30);
            btnTheme = new RectangleF(btnMin.X - 42, topR.Y + 12, 34, 34);
            connectText = connected ? "Desconectar" : "Conectar";
            float cw = Math.Max(92f, MeasW(connectText, fBtn) + 34f);
            btnConnect = new RectangleF(btnTheme.X - 10 - cw, topR.Y + 13, cw, 32);
            float sw2 = Math.Max(78f, MeasW(statusText, fPill) + 44f);
            pillR = new RectangleF(btnConnect.X - 10 - sw2, topR.Y + 13, sw2, 32);
            AddHot(btnClose, K_CLOSE, 0); AddHot(btnMin, K_MIN, 0); AddHot(btnTheme, K_THEME, 0); AddHot(btnConnect, K_CONNECT, 0);

            footR = new RectangleF(392, 668, 420, 48);
            AddHot(new RectangleF(footR.X + 28, footR.Y + 6, 36, 36), K_POWER, 0);
            AddHot(new RectangleF(footR.X + 318, footR.Y + 7, 34, 34), K_PREV, 0);
            AddHot(new RectangleF(footR.X + 358, footR.Y + 7, 34, 34), K_NEXT, 0);

            float x = area.X, y = area.Y, w = area.Width, h = area.Height;
            if (viewIdx == 0)
            {
                prevCard = new RectangleF(x, y, 600, h);
                float rx = x + 614, rw = w - 614;
                ringCard = new RectangleF(rx, y, rw, 246);
                colorCard = new RectangleF(rx, y + 258, rw, 192);
                speedCard = new RectangleF(rx, y + 462, rw, 104);
                ringC = new PointF(ringCard.X + rw / 2f, ringCard.Y + 142);
                ringR = 70f;
                if (connected) AddHot(U.Circle(ringC.X, ringC.Y, ringR + 26), K_RING, 0);

                trackHue = new RectangleF(colorCard.X + 20, colorCard.Y + 62, colorCard.Width - 40, 10);
                trackSat = new RectangleF(colorCard.X + 20, colorCard.Y + 110, colorCard.Width - 40, 10);
                trackSpeed = new RectangleF(speedCard.X + 20, speedCard.Y + 64, speedCard.Width - 40, 10);
                bool cOn = connected && !Data.NoColor(effect);
                bool sOn = connected && !Data.NoSpeed(effect);
                if (cOn)
                {
                    AddHot(U.Inflate(trackHue, 10), K_HUE, 0);
                    AddHot(U.Inflate(trackSat, 10), K_SAT, 0);
                    for (i = 0; i < swRects.Length; i++)
                    {
                        float sx = colorCard.X + 20 + i * 41f;
                        swRects[i] = new RectangleF(sx, colorCard.Y + 148, 26, 26);
                        AddHot(U.Inflate(swRects[i], 4), K_SWATCH, i);
                    }
                }
                if (sOn) AddHot(U.Inflate(trackSpeed, 10), K_SPEED, 0);
            }
            else if (viewIdx == 1)
            {
                effCard = new RectangleF(x, y, w, h);
                float gap = 10f, cw2 = (w - 40 - gap * 3) / 4f, ch2 = 46f;
                for (i = 0; i < Data.EFFECTS.Length; i++)
                {
                    int row = i / 4, col = i % 4;
                    chipRects[i] = new RectangleF(x + 20 + col * (cw2 + gap), y + 52 + row * (ch2 + gap), cw2, ch2);
                    AddHot(chipRects[i], K_CHIP, i);
                }
            }
            else if (viewIdx == 2)
            {
                scCard = new RectangleF(x, y, w, h);
                float gap = 12f, cw3 = (w - 40 - gap * 2) / 3f, ch3 = 140f;
                for (i = 0; i < Data.SCENES.Length; i++)
                {
                    int row = i / 3, col = i % 3;
                    sceneRects[i] = new RectangleF(x + 20 + col * (cw3 + gap), y + 52 + row * (ch3 + gap), cw3, ch3);
                    AddHot(sceneRects[i], K_SCENE, i);
                }
            }
        }

        // ---------- ratón ----------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            PointF p = new PointF(e.X, e.Y);
            if (dragKind != 0) { UpdateDrag(p); return; }
            BuildLayout();
            Hot h = HitAt(p);
            Cursor = h != null ? Cursors.Hand : Cursors.Default;
            int hk = h != null ? h.Kind : 0, ha = h != null ? h.Arg : 0;
            if (hk != hovKind || ha != hovArg) { hovKind = hk; hovArg = ha; Invalidate(); }
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            PointF p = new PointF(e.X, e.Y);
            BuildLayout();
            Hot h = HitAt(p);
            if (h != null)
            {
                if (h.Kind == K_RING || h.Kind == K_HUE || h.Kind == K_SAT || h.Kind == K_SPEED) { dragKind = h.Kind; UpdateDrag(p); return; }
                pressKind = h.Kind; pressArg = h.Arg;
                return;
            }
            if (topR.Contains(p)) { ReleaseCapture(); SendMessage(Handle, 0xA1, (IntPtr)2, IntPtr.Zero); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (dragKind != 0) { dragKind = 0; return; }
            if (pressKind == 0) return;
            BuildLayout();
            Hot h = HitAt(new PointF(e.X, e.Y));
            int pk = pressKind, pa = pressArg;
            pressKind = 0; pressArg = 0;
            if (h != null && h.Kind == pk && h.Arg == pa) Activate(pk, pa);
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hovKind != 0) { hovKind = 0; hovArg = 0; Invalidate(); }
        }
        void UpdateDrag(PointF p)
        {
            if (dragKind == K_RING)
            {
                double t = U.RingT(p.X - ringC.X, p.Y - ringC.Y);
                SetBrightness((int)Math.Round(t * 255));
            }
            else
            {
                RectangleF tr = dragKind == K_HUE ? trackHue : (dragKind == K_SAT ? trackSat : trackSpeed);
                double t = U.Clamp01((p.X - tr.X) / tr.Width);
                int v = (int)Math.Round(t * 255);
                if (dragKind == K_HUE) SetColor(v, sat);
                else if (dragKind == K_SAT) SetColor(hue, v);
                else SetSpeed(v);
            }
        }
        void Activate(int kind, int arg)
        {
            switch (kind)
            {
                case K_RAIL: viewIdx = arg; hovKind = 0; hovArg = 0; Invalidate(); break;
                case K_THEME: lightTheme = !lightTheme; T = lightTheme ? ThemeDef.LightT() : ThemeDef.Dark(); RebuildBg(); SaveTheme(); Invalidate(); break;
                case K_MIN: WindowState = FormWindowState.Minimized; break;
                case K_CLOSE: Close(); break;
                case K_CONNECT: OnConnectButton(); break;
                case K_SWATCH: SetColor(Data.SWATCHES[arg][0], Data.SWATCHES[arg][1]); break;
                case K_CHIP: SetEffect(arg); break;
                case K_SCENE: ApplyScene(arg); break;
                case K_POWER: SetEffect(effect == 0 ? (lastEffect == 0 ? 1 : lastEffect) : 0); break;
                case K_PREV: SetEffect((effect + Data.EFFECTS.Length - 1) % Data.EFFECTS.Length); break;
                case K_NEXT: SetEffect((effect + 1) % Data.EFFECTS.Length); break;
            }
        }

        // ---------- pintado ----------
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            BuildLayout();
            g.DrawImageUnscaled(bg, 0, 0);
            DrawGlows(g);
            DrawRail(g);
            DrawTopbar(g);
            if (viewIdx == 0) PaintLights(g);
            else if (viewIdx == 1) PaintEffects(g);
            else if (viewIdx == 2) PaintScenes(g);
            else PaintInfo(g);
            DrawFooter(g);
            DrawToast(g);
        }

        void DrawCard(Graphics g, RectangleF r)
        {
            U.FillRound(g, new RectangleF(r.X, r.Y + 5, r.Width, r.Height), 22, T.Light ? Color.FromArgb(16, 60, 50, 30) : Color.FromArgb(28, 0, 0, 0));
            U.FillRound(g, r, 22, T.Glass);
            U.DrawRound(g, r, 22, T.Line, 1f);
        }

        void DrawGlows(Graphics g)
        {
            if (effect == 0) return;
            double baseA = Math.Max(0.06, brightness / 255.0) * (connected ? 1.0 : 0.35);
            if (connected && effect == 2) baseA *= breathMul;
            bool field = Data.IsField(effect);
            double hs = field ? phaseShift : 0;
            double S = sat / 255.0;
            Color c1 = U.Hsl(U.Norm255(hue + hs) / 255.0, S, 0.5);
            Color c2 = U.Hsl(U.Norm255(hue + 40 + hs) / 255.0, S, 0.5);
            U.SoftEllipse(g, new RectangleF(-120, -260, 960, 780), U.Al(c1, baseA * 0.16), U.Al(c1, 0));
            U.SoftEllipse(g, new RectangleF(W - 900, H - 820, 1080, 900), U.Al(c2, baseA * 0.12), U.Al(c2, 0));
        }

        void DrawRail(Graphics g)
        {
            U.FillRound(g, railR, 22, T.Glass);
            U.DrawRound(g, railR, 22, T.Line, 1f);
            Color ac = Accent;
            RectangleF brand = new RectangleF(railR.X + 18, railR.Y + 14, 34, 34);
            U.FillRound(g, U.Inflate(brand, 6), 18, U.Al(ac, 0.28));
            Color[] cols = { U.Rgb(0xff5470), U.Rgb(0xffd166), U.Rgb(0x06d6a0), U.Rgb(0x4cc9f0), U.Rgb(0x8a6cff), U.Rgb(0xff5470) };
            using (LinearGradientBrush lgb = U.MultiGrad(brand, 45f, cols)) U.FillRound(g, brand, 12, lgb);

            for (int i = 0; i < 4; i++)
            {
                RectangleF r = railRects[i];
                bool on = viewIdx == i, hov = hovKind == K_RAIL && hovArg == i;
                if (on)
                {
                    U.DrawRound(g, r, 15, U.Al(ac, 0.30), 4f);
                    U.FillRound(g, r, 15, T.Glass2);
                    U.DrawRound(g, r, 15, T.Line, 1f);
                }
                else if (hov) U.FillRound(g, r, 15, T.Glass2);
                RectangleF ib = new RectangleF(r.X + (r.Width - 21) / 2f, r.Y + (r.Height - 21) / 2f, 21, 21);
                Color ic = on ? T.Text : (hov ? T.Text : T.Dim);
                float iw = 1.7f;
                if (i == 0) Ico.Bulb(g, ib, ic, iw);
                else if (i == 1) Ico.Sparkle(g, ib, ic, iw);
                else if (i == 2) Ico.Layers(g, ib, ic, iw);
                else Ico.Info(g, ib, ic, iw);
            }
        }

        void DrawTopbar(Graphics g)
        {
            U.FillRound(g, topR, 22, T.Glass);
            U.DrawRound(g, topR, 22, T.Line, 1f);
            U.Text(g, "Skyloong GK75 Q2", fTitle, T.Text, topR.X + 20, topR.Y + 9);
            U.Text(g, "Estudio RGB · VIA / QMK", fSmall, T.Dim, topR.X + 20, topR.Y + 32);

            // estado
            U.FillRound(g, pillR, 16, T.Glass);
            U.DrawRound(g, pillR, 16, T.Line, 1f);
            Color dotC = statusKind == 1 ? U.Rgb(0x3ddc84) : (statusKind == 2 ? U.Rgb(0xff5470) : T.Dim);
            float dx = pillR.X + 14, dy = pillR.Y + pillR.Height / 2f;
            if (statusKind != 0) U.FillEllipse(g, U.Circle(dx + 4, dy, 8), U.Al(dotC, 0.28));
            U.FillEllipse(g, U.Circle(dx + 4, dy, 4), dotC);
            U.TextIn(g, statusText, fPill, statusKind == 0 ? T.Dim : T.Text, new RectangleF(pillR.X + 26, pillR.Y, pillR.Width - 34, pillR.Height), 0);

            // conectar
            bool chov = hovKind == K_CONNECT;
            U.FillRound(g, btnConnect, 16, T.Glass2);
            if (chov) U.DrawRound(g, btnConnect, 16, U.Al(Accent, 0.65), 4.5f);
            U.DrawRound(g, btnConnect, 16, chov ? U.Al(Accent, 0.8) : T.Line, 1f);
            U.TextIn(g, connectText, fBtn, T.Text, btnConnect, 1);

            // tema
            bool thov = hovKind == K_THEME;
            U.FillRound(g, btnTheme, 17, T.Glass2);
            U.DrawRound(g, btnTheme, 17, thov ? U.Al(Accent, 0.7) : T.Line, 1f);
            RectangleF ti = new RectangleF(btnTheme.X + 8, btnTheme.Y + 8, 18, 18);
            if (lightTheme) Ico.Moon(g, ti, T.Text, 1.7f); else Ico.Sun(g, ti, T.Text, 1.7f);

            // minimizar / cerrar
            bool mhov = hovKind == K_MIN, xhov = hovKind == K_CLOSE;
            if (mhov) U.FillRound(g, btnMin, 9, T.Glass2);
            if (xhov) U.FillRound(g, btnClose, 9, U.Rgb(0xd93a4a));
            Ico.Minus(g, new RectangleF(btnMin.X + 5, btnMin.Y + 5, 20, 20), T.Text, 1.7f);
            Ico.Cross(g, new RectangleF(btnClose.X + 5, btnClose.Y + 5, 20, 20), xhov ? Color.White : T.Text, 1.7f);
        }

        void DrawFooter(Graphics g)
        {
            U.FillRound(g, new RectangleF(footR.X, footR.Y + 4, footR.Width, footR.Height), 24, T.Light ? Color.FromArgb(16, 60, 50, 30) : Color.FromArgb(28, 0, 0, 0));
            U.FillRound(g, footR, 24, T.Glass);
            U.DrawRound(g, footR, 24, T.Line, 1f);
            bool on = connected && effect != 0;
            Color green = U.Rgb(0x3ddc84);

            RectangleF pr = new RectangleF(footR.X + 28, footR.Y + 6, 36, 36);
            bool phov = hovKind == K_POWER;
            if (on) { U.FillEllipse(g, U.Circle(pr.X + 18, pr.Y + 18, 24), U.Al(green, phov ? 0.35 : 0.22)); U.FillEllipse(g, pr, U.Al(green, 0.10)); }
            else if (phov) U.FillEllipse(g, pr, T.Glass2);
            using (Pen pen = new Pen(on ? U.Al(green, 0.6) : T.Line, 1f)) g.DrawEllipse(pen, pr);
            Ico.Power(g, new RectangleF(pr.X + 8, pr.Y + 8, 20, 20), on ? green : T.Dim, 1.9f);

            RectangleF tr = new RectangleF(footR.X + 72, footR.Y + 4, 236, 40);
            U.TextIn(g, connected ? Data.EFFECTS[effect] : "—", fBtn, T.Text, new RectangleF(tr.X, tr.Y + 1, tr.Width, 20), 1);
            U.TextIn(g, connected ? ("Efecto " + effect + " de 22") : "Sin conexión", fSmall, T.Dim, new RectangleF(tr.X, tr.Y + 20, tr.Width, 18), 1);

            RectangleF pv = new RectangleF(footR.X + 318, footR.Y + 7, 34, 34);
            RectangleF nx = new RectangleF(footR.X + 358, footR.Y + 7, 34, 34);
            bool ph = hovKind == K_PREV, nh = hovKind == K_NEXT;
            if (ph) U.FillEllipse(g, pv, T.Glass2);
            if (nh) U.FillEllipse(g, nx, T.Glass2);
            using (Pen pen = new Pen(T.Line, 1f)) { g.DrawEllipse(pen, pv); g.DrawEllipse(pen, nx); }
            Ico.Chevron(g, new RectangleF(pv.X + 7, pv.Y + 7, 20, 20), ph ? T.Text : T.Dim, 2f, true);
            Ico.Chevron(g, new RectangleF(nx.X + 7, nx.Y + 7, 20, 20), nh ? T.Text : T.Dim, 2f, false);
        }

        void DrawToast(Graphics g)
        {
            if (toastUntil == 0 || clock.ElapsedMilliseconds > toastUntil) return;
            float tw = Math.Min(280, MeasW(toastMsg, fPill) + 28);
            RectangleF r = new RectangleF(W - 14 - tw, 674, tw, 36);
            Color bgc = T.Light ? Color.FromArgb(240, 255, 255, 255) : Color.FromArgb(240, 0x22, 0x22, 0x2b);
            U.FillRound(g, r, 14, bgc);
            U.DrawRound(g, r, 14, toastErr ? U.Al(U.Rgb(0xff5470), 0.6) : T.Line, 1f);
            U.TextIn(g, toastMsg, fPill, T.Text, new RectangleF(r.X + 14, r.Y, r.Width - 28, r.Height), 1);
        }

        // ---------- vista Luces ----------
        void PaintLights(Graphics g)
        {
            DrawCard(g, prevCard);
            U.Text(g, "VISTA DEL TECLADO", fH2, T.Dim, prevCard.X + 20, prevCard.Y + 16);
            U.TextIn(g, connected ? Data.EFFECTS[effect] : "Sin conexión", fSmall, connected ? Accent : T.Dim,
                new RectangleF(prevCard.X + 150, prevCard.Y + 14, prevCard.Width - 170, 18), 2);

            RectangleF ka = new RectangleF(prevCard.X + 26, prevCard.Y + 56, prevCard.Width - 52, prevCard.Height - 56 - 48);
            float unit = Math.Min(ka.Width / Data.KB_W, ka.Height / Data.KB_H);
            float kw = Data.KB_W * unit, kh = Data.KB_H * unit;
            float kx = ka.X + (ka.Width - kw) / 2f, ky = ka.Y + (ka.Height - kh) / 2f;
            kbRect = new RectangleF(kx, ky, kw, kh);
            PaintKeyboard(g, kx, ky, unit);
            U.TextIn(g, "Vista aproximada · el efecto real lo ejecuta el teclado", fTiny, T.Dim,
                new RectangleF(prevCard.X, prevCard.Bottom - 36, prevCard.Width, 16), 1);

            PaintRingCard(g);
            PaintColorCard(g);
            PaintSpeedCard(g);
        }

        void PaintKeyboard(Graphics g, float kx, float ky, float unit)
        {
            int e = effect; bool off = e == 0;
            double baseA = Math.Max(0.06, brightness / 255.0) * (connected ? 1.0 : 0.35);
            if (connected && e == 2) baseA *= breathMul;
            bool field = Data.IsField(e);
            double S = sat / 255.0;
            double hshift = field ? phaseShift : 0;
            float kw = Data.KB_W * unit, kh = Data.KB_H * unit;

            if (!off)
            {
                Color gc = U.Hsl(U.Norm255(hue + hshift) / 255.0, S, 0.55);
                U.SoftEllipse(g, new RectangleF(kx - 30, ky + kh * 0.30f, kw + 60, kh * 1.05f), U.Al(gc, baseA * 0.42), U.Al(gc, 0));
            }

            float rr = unit * 0.13f;
            for (int ri = 0; ri < Data.KB_ROWS.Length; ri++)
            {
                KeyDef[] row = Data.KB_ROWS[ri];
                for (int c = 0; c < row.Length; c++)
                {
                    KeyDef k = row[c];
                    RectangleF r = new RectangleF(kx + (k.X + 0.05f) * unit, ky + (ri + 0.09f) * unit, (k.W - 0.1f) * unit, 0.82f * unit);
                    Color glow = Color.Empty;
                    if (!off)
                    {
                        double kd = U.Norm255(hue + hshift + (field ? (k.X * 11f + ri * 17f) : 0));
                        glow = U.Hsl(kd / 255.0, S, 0.60);
                        U.FillRound(g, U.Inflate(r, 3.2f), rr + 3f, U.Al(glow, baseA * 0.30));
                    }
                    using (LinearGradientBrush lgb = new LinearGradientBrush(new RectangleF(r.X - 1, r.Y - 1, r.Width + 2, r.Height + 2), T.Cap1, T.Cap2, 90f))
                        U.FillRound(g, r, rr, lgb);
                    U.DrawRound(g, r, rr, T.CapLine, 1f);
                    if (k.L.Length > 0) U.TextIn(g, k.L, fKey, T.Dim, r, 1);
                }
            }
            // knob (encoder) arriba a la derecha
            RectangleF kn = new RectangleF(kx + Data.KNOB_X * unit, ky + Data.KNOB_Y * unit, Data.KNOB_W * unit, Data.KNOB_W * unit);
            if (!off)
            {
                double kd = U.Norm255(hue + hshift + 200);
                Color glow = U.Hsl(kd / 255.0, S, 0.60);
                U.FillEllipse(g, U.Inflate(kn, 3.2f), U.Al(glow, baseA * 0.30));
            }
            using (GraphicsPath ep = new GraphicsPath())
            {
                ep.AddEllipse(kn);
                using (PathGradientBrush pgb = new PathGradientBrush(ep))
                {
                    pgb.CenterPoint = new PointF(kn.X + kn.Width * 0.38f, kn.Y + kn.Height * 0.32f);
                    pgb.CenterColor = T.Cap1;
                    pgb.SurroundColors = new Color[] { T.Cap2 };
                    g.FillPath(pgb, ep);
                }
            }
            using (Pen pen = new Pen(T.CapLine, 1f)) g.DrawEllipse(pen, kn);
            using (Pen pen = new Pen(T.Dim, 1.6f))
                g.DrawEllipse(pen, kn.X + kn.Width * 0.37f, kn.Y + kn.Height * 0.37f, kn.Width * 0.26f, kn.Height * 0.26f);
        }

        void PaintRingCard(Graphics g)
        {
            DrawCard(g, ringCard);
            double am = connected ? 1.0 : 0.45;
            U.Text(g, "BRILLO", fH2, U.Al(T.Dim, am), ringCard.X + 20, ringCard.Y + 16);
            float t = brightness / 255f;
            Color ac = Accent;
            RectangleF rr = U.Circle(ringC.X, ringC.Y, ringR);
            using (Pen p = new Pen(U.Fade(T.Line, am), 9f))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawArc(p, rr, 135f, 270f);
            }
            if (t > 0.003f)
            {
                using (Pen pg = new Pen(U.Al(ac, 0.30 * am), 17f)) { pg.StartCap = LineCap.Round; pg.EndCap = LineCap.Round; g.DrawArc(pg, rr, 135f, 270f * t); }
                using (Pen pp = new Pen(U.Al(ac, 0.95 * am), 9f)) { pp.StartCap = LineCap.Round; pp.EndCap = LineCap.Round; g.DrawArc(pp, rr, 135f, 270f * t); }
            }
            double ang = (135.0 + 270.0 * t) * Math.PI / 180.0;
            float nx = ringC.X + ringR * (float)Math.Cos(ang), ny = ringC.Y + ringR * (float)Math.Sin(ang);
            U.FillEllipse(g, U.Circle(nx, ny, 13), U.Al(ac, 0.30 * am));
            U.FillEllipse(g, U.Circle(nx, ny, 8), U.Al(Color.White, 0.96 * am));
            using (Pen pk = new Pen(U.Al(ac, 0.95 * am), 2.2f)) g.DrawEllipse(pk, U.Circle(nx, ny, 8));
            U.TextIn(g, ((int)Math.Round(brightness / 255.0 * 100)) + "%", fBig, U.Al(T.Text, am), new RectangleF(ringC.X - 70, ringC.Y - 33, 140, 38), 1);
            U.TextIn(g, "Brillo", fTiny, U.Al(T.Dim, am), new RectangleF(ringC.X - 70, ringC.Y + 6, 140, 16), 1);
        }

        void PaintColorCard(Graphics g)
        {
            DrawCard(g, colorCard);
            bool en = connected && !Data.NoColor(effect);
            double am = en ? 1.0 : 0.45;
            U.Text(g, "COLOR", fH2, U.Al(T.Dim, am), colorCard.X + 20, colorCard.Y + 16);
            U.Text(g, "Tono", fSmall, U.Al(T.Dim, am), colorCard.X + 20, colorCard.Y + 40);
            U.TextIn(g, ((int)Math.Round(hue / 255.0 * 360)) + "°", fSmall, U.Al(T.Text, am), new RectangleF(colorCard.Right - 90, colorCard.Y + 38, 70, 18), 2);
            DrawSlider(g, trackHue, hue / 255f, en, 1, am);
            U.Text(g, "Saturación", fSmall, U.Al(T.Dim, am), colorCard.X + 20, colorCard.Y + 88);
            U.TextIn(g, ((int)Math.Round(sat / 255.0 * 100)) + "%", fSmall, U.Al(T.Text, am), new RectangleF(colorCard.Right - 90, colorCard.Y + 86, 70, 18), 2);
            DrawSlider(g, trackSat, sat / 255f, en, 2, am);

            for (int i = 0; i < Data.SWATCHES.Length; i++)
            {
                RectangleF r = swRects[i];
                int sh = Data.SWATCHES[i][0], ss = Data.SWATCHES[i][1];
                Color c = ss == 0 ? Color.White : U.Hsl(Hue01(sh), 1.0, 0.5);
                bool active = sh == hue && ss == sat;
                if (active)
                {
                    U.FillEllipse(g, U.Inflate(r, 5), U.Al(Accent, 0.30 * am));
                    using (Pen p = new Pen(U.Al(Accent, 0.95 * am), 2f)) g.DrawEllipse(p, U.Inflate(r, 3));
                }
                U.FillEllipse(g, r, U.Al(c, en ? 1.0 : 0.5));
                using (Pen p = new Pen(U.Fade(T.Line, am), 1f)) g.DrawEllipse(p, r);
            }
        }

        void PaintSpeedCard(Graphics g)
        {
            DrawCard(g, speedCard);
            bool en = connected && !Data.NoSpeed(effect);
            double am = en ? 1.0 : 0.45;
            U.Text(g, "VELOCIDAD", fH2, U.Al(T.Dim, am), speedCard.X + 20, speedCard.Y + 16);
            U.Text(g, "Velocidad del efecto", fSmall, U.Al(T.Dim, am), speedCard.X + 20, speedCard.Y + 40);
            U.TextIn(g, ((int)Math.Round(speed / 255.0 * 100)) + "%", fSmall, U.Al(T.Text, am), new RectangleF(speedCard.Right - 90, speedCard.Y + 38, 70, 18), 2);
            DrawSlider(g, trackSpeed, speed / 255f, en, 0, am);
        }

        void DrawSlider(Graphics g, RectangleF tr, float t, bool en, int style, double am)
        {
            Color ac = Accent;
            float h = tr.Height;
            if (style == 1)
            {
                Color[] cols = new Color[7];
                double[] stops = { 0, 60, 120, 180, 240, 300, 360 };
                for (int i = 0; i < 7; i++) cols[i] = U.Al(U.Hsl(stops[i] / 360.0, 1, 0.5), 0.95);
                using (LinearGradientBrush lgb = U.MultiGrad(tr, 0f, cols)) U.FillRound(g, tr, h / 2f, lgb);
            }
            else if (style == 2)
            {
                using (LinearGradientBrush lgb = new LinearGradientBrush(new RectangleF(tr.X - 1, tr.Y - 1, tr.Width + 2, tr.Height + 2), U.Al(U.Hsl(Hue01(hue), 0, 0.5), 0.9), U.Al(U.Hsl(Hue01(hue), 1, 0.5), 0.95), 0f))
                    U.FillRound(g, tr, h / 2f, lgb);
            }
            else
            {
                U.FillRound(g, tr, h / 2f, U.Fade(T.Line, am));
                float fw = Math.Max(h, tr.Width * t);
                U.FillRound(g, new RectangleF(tr.X, tr.Y, fw, h), h / 2f, U.Al(ac, en ? 0.85 : 0.45 * am));
            }
            float tx = tr.X + tr.Width * t, ty = tr.Y + h / 2f;
            U.FillEllipse(g, U.Circle(tx, ty, 14), U.Al(ac, 0.30 * am));
            U.FillEllipse(g, U.Circle(tx, ty, 8.5f), U.Al(Color.White, 0.96 * am));
            using (Pen p = new Pen(U.Al(ac, 0.95 * am), 2.4f)) g.DrawEllipse(p, U.Circle(tx, ty, 8.5f));
        }

        // ---------- vista Efectos ----------
        void PaintEffects(Graphics g)
        {
            DrawCard(g, effCard);
            U.Text(g, "EFECTOS (23)", fH2, T.Dim, effCard.X + 20, effCard.Y + 16);
            Color ac = Accent;
            for (int i = 0; i < Data.EFFECTS.Length; i++)
            {
                RectangleF r = chipRects[i];
                bool on = i == effect, hov = hovKind == K_CHIP && hovArg == i;
                if (on)
                {
                    U.DrawRound(g, r, 16, U.Al(ac, 0.22), 9f);
                    U.FillRound(g, r, 16, U.Al(ac, 0.12));
                    U.DrawRound(g, r, 16, U.Al(ac, 0.75), 1.4f);
                }
                else
                {
                    U.FillRound(g, r, 16, hov ? T.Glass2 : T.Glass);
                    U.DrawRound(g, r, 16, T.Line, 1f);
                }
                RectangleF badge = new RectangleF(r.X + 12, r.Y + 10, 26, 26);
                U.FillRound(g, badge, 9, on ? ac : T.Glass2);
                if (!on) U.DrawRound(g, badge, 9, T.Line, 1f);
                U.TextIn(g, i.ToString(), fChipNum, on ? Color.White : T.Dim, badge, 1);
                U.TextIn(g, Data.EFFECTS[i], fChip, T.Text, new RectangleF(badge.Right + 10, r.Y, r.Width - 58, r.Height), 0);
            }
        }

        // ---------- vista Escenas ----------
        void PaintScenes(Graphics g)
        {
            DrawCard(g, scCard);
            U.Text(g, "ESCENAS", fH2, T.Dim, scCard.X + 20, scCard.Y + 16);
            for (int i = 0; i < Data.SCENES.Length; i++)
            {
                SceneDef s = Data.SCENES[i];
                RectangleF r = sceneRects[i];
                bool hov = hovKind == K_SCENE && hovArg == i;
                if (hov) U.FillRound(g, new RectangleF(r.X, r.Y + 4, r.Width, r.Height), 18, Color.FromArgb(T.Light ? 18 : 46, 0, 0, 0));
                U.FillRound(g, r, 18, hov ? T.Glass2 : T.Glass);
                U.DrawRound(g, r, 18, hov ? U.Al(Accent, 0.5) : T.Line, 1f);
                RectangleF strip = new RectangleF(r.X + 14, r.Y + 14, r.Width - 28, 44);
                using (GraphicsPath clip = U.Round(strip, 12))
                {
                    GraphicsState gs = g.Save();
                    g.SetClip(clip, CombineMode.Intersect);
                    if (s.E == 0)
                    {
                        using (LinearGradientBrush lgb = new LinearGradientBrush(strip, U.Rgb(0x33333a), U.Rgb(0x111114), 0f)) g.FillRectangle(lgb, strip);
                    }
                    else if (s.H < 0)
                    {
                        Color[] rc = { U.Rgb(0xff0000), U.Rgb(0xffff00), U.Rgb(0x00ff00), U.Rgb(0x00ffff), U.Rgb(0x0000ff), U.Rgb(0xff00ff), U.Rgb(0xff0000) };
                        using (LinearGradientBrush lgb = U.MultiGrad(strip, 0f, rc)) g.FillRectangle(lgb, strip);
                    }
                    else
                    {
                        double hs = s.S / 255.0;
                        Color c1 = U.Hsl(Hue01(s.H), hs, 0.55), c2 = U.Hsl(Hue01(s.H + 90), hs, 0.55), c3 = U.Hsl(Hue01(s.H + 180), hs, 0.55);
                        using (LinearGradientBrush lgb = U.MultiGrad(strip, 0f, new Color[] { c1, c2, c3 })) g.FillRectangle(lgb, strip);
                    }
                    g.Restore(gs);
                }
                U.Text(g, s.Name, fScName, T.Text, r.X + 14, r.Y + 68);
                U.Text(g, s.Sub, fScSub, T.Dim, r.X + 14, r.Y + 92);
            }
        }

        // ---------- vista Info ----------
        List<string> WrapLines(Graphics g, string text, Font f, float maxW)
        {
            List<string> lines = new List<string>();
            string[] words = text.Split(' ');
            string cur = "";
            foreach (string wd in words)
            {
                string test = cur.Length == 0 ? wd : cur + " " + wd;
                if (cur.Length > 0 && U.Size(g, test, f).Width > maxW) { lines.Add(cur); cur = wd; }
                else cur = test;
            }
            if (cur.Length > 0) lines.Add(cur);
            return lines;
        }
        float Para(Graphics g, string text, Font f, Color c, float x, float y, float maxW, float lineH)
        {
            foreach (string l in WrapLines(g, text, f, maxW)) { U.Text(g, l, f, c, x, y); y += lineH; }
            return y;
        }
        float Bullet(Graphics g, string text, float x, float y, float maxW)
        {
            U.FillEllipse(g, new RectangleF(x + 3, y + 8, 4.5f, 4.5f), T.Dim);
            return Para(g, text, fBody, T.Dim, x + 18, y, maxW - 18, 21f);
        }

        void PaintInfo(Graphics g)
        {
            DrawCard(g, area);
            float x = area.X + 30, y = area.Y + 22, maxW = area.Width - 60;
            U.Text(g, "Esta app", fH3, T.Text, x, y); y += 24;
            y = Para(g, "Controla la iluminación RGB del Skyloong GK75 Q2 (ANSI) directamente por USB, como una app nativa de Windows: habla el mismo protocolo que usa VIA (raw-HID, interfaz 0xFF60/0x61, canal rgb_matrix). El efecto, el color, el brillo y la velocidad se aplican en vivo y se guardan en la memoria del teclado (EEPROM) automáticamente, un segundo después del último cambio.", fBody, T.Dim, x, y, maxW, 21f);
            y += 12;
            U.Text(g, "Requisitos", fH3, T.Text, x, y); y += 24;
            y = Bullet(g, "Windows 10 u 11 con el teclado conectado por USB (el GK75 Q2 es solo con cable).", x, y, maxW);
            y = Bullet(g, "No hace falta instalar nada más: el .exe es autocontenido y usa componentes incluidos en Windows.", x, y, maxW);
            y = Bullet(g, "Solo una aplicación puede usar el teclado a la vez: si VIA, GK6X o SignalRGB está abierto, ciérralo.", x, y, maxW);
            y += 8;
            string warn = "Si no conecta: cierra VIA, GK6X/GK6XPlus, SignalRGB u otra app que tenga el teclado abierto y pulsa «Conectar».";
            List<string> wl = WrapLines(g, warn, fBody, maxW - 30);
            float wh = wl.Count * 20f + 14f;
            U.FillRound(g, new RectangleF(x, y, maxW, wh), 12, T.Glass2);
            U.FillRound(g, new RectangleF(x, y, 3, wh), 1.5f, U.Rgb(0xffb454));
            float wy = y + 7;
            foreach (string l in wl) { U.Text(g, l, fBody, T.Text, x + 16, wy); wy += 20f; }
            y += wh + 12;
            U.Text(g, "Límites del firmware", fH3, T.Text, x, y); y += 24;
            y = Bullet(g, "El control es global: el firmware QMK+VIA de este teclado solo expone efecto, brillo, velocidad y un color por zonas. El RGB por tecla individual requeriría firmware VialRGB, que esta placa no trae.", x, y, maxW);
            y = Bullet(g, "La vista previa animada es una aproximación visual; el efecto real lo ejecuta el teclado.", x, y, maxW);
            y = Bullet(g, "Los efectos Lluvia jellybean y Lluvia digital ignoran el color, y Apagado ignora color y velocidad (igual que en VIA).", x, y, maxW);
            y += 12;
            U.Text(g, "Atajos del teclado físico", fH3, T.Text, x, y); y += 24;
            y = Para(g, "Puedes seguir cambiando brillo y efecto con las teclas Fn del propio teclado; la app refleja esos valores al conectar y guarda ambos ajustes en la misma memoria.", fBody, T.Dim, x, y, maxW, 21f);
        }
    }

    static class Program
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
