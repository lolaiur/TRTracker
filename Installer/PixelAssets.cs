using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TRTrackerInstaller
{
    /// <summary>
    /// Fast pinned 32-bit ARGB virtual pixel framebuffer (zero per-frame GDI+ brush/pen
    /// allocations). Everything renders onto an exact integer pixel grid and blits at 2x
    /// nearest-neighbor scale, ensuring zero Windows GUI chrome or antialiased fonts appear.
    /// </summary>
    internal sealed class PixelBuffer : IDisposable
    {
        public readonly int Width;
        public readonly int Height;
        public readonly int[] Pixels;

        private GCHandle _handle;
        public readonly Bitmap Bitmap;

        public PixelBuffer(int width, int height)
        {
            Width = width;
            Height = height;
            Pixels = new int[width * height];
            _handle = GCHandle.Alloc(Pixels, GCHandleType.Pinned);
            Bitmap = new Bitmap(width, height, width * 4, PixelFormat.Format32bppArgb, _handle.AddrOfPinnedObject());
        }

        public static int Rgb(int r, int g, int b)
        {
            return unchecked((int)(0xFF000000u | ((uint)(r & 0xFF) << 16) | ((uint)(g & 0xFF) << 8) | (uint)(b & 0xFF)));
        }

        public static int Argb(int a, int r, int g, int b)
        {
            return unchecked((int)(((uint)(a & 0xFF) << 24) | ((uint)(r & 0xFF) << 16) | ((uint)(g & 0xFF) << 8) | (uint)(b & 0xFF)));
        }

        public void Clear(int color)
        {
            for (int i = 0; i < Pixels.Length; i++) Pixels[i] = color;
        }

        public void SetPixel(int x, int y, int color)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
            Pixels[y * Width + x] = color;
        }

        public void BlendPixel(int x, int y, int r, int g, int b, int alpha)
        {
            if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || alpha <= 0) return;
            if (alpha >= 255)
            {
                Pixels[y * Width + x] = Rgb(r, g, b);
                return;
            }
            int idx = y * Width + x;
            int dst = Pixels[idx];
            int dr = (dst >> 16) & 0xFF;
            int dg = (dst >> 8) & 0xFF;
            int db = dst & 0xFF;
            int inv = 255 - alpha;
            int nr = (r * alpha + dr * inv) >> 8;
            int ng = (g * alpha + dg * inv) >> 8;
            int nb = (b * alpha + db * inv) >> 8;
            Pixels[idx] = Rgb(nr, ng, nb);
        }

        public void AddGlowCircle(int cx, int cy, int radius, int r, int g, int b, int maxAlpha)
        {
            int r2 = radius * radius;
            int minY = Math.Max(0, cy - radius);
            int maxY = Math.Min(Height - 1, cy + radius);
            int minX = Math.Max(0, cx - radius);
            int maxX = Math.Min(Width - 1, cx + radius);

            for (int y = minY; y <= maxY; y++)
            {
                int dy = y - cy;
                int dy2 = dy * dy;
                for (int x = minX; x <= maxX; x++)
                {
                    int dx = x - cx;
                    int d2 = dx * dx + dy2;
                    if (d2 >= r2) continue;
                    // Quantized 4-band retro dithered glow falloff
                    int t = 255 - (d2 * 255) / r2;
                    int a = (t * maxAlpha) >> 8;
                    if (a > 0) BlendPixel(x, y, r, g, b, a);
                }
            }
        }

        public void FillRect(int x, int y, int w, int h, int color)
        {
            int x0 = x < 0 ? 0 : x;
            int y0 = y < 0 ? 0 : y;
            int x1 = x + w > Width ? Width : x + w;
            int y1 = y + h > Height ? Height : y + h;
            for (int py = y0; py < y1; py++)
            {
                int row = py * Width;
                for (int px = x0; px < x1; px++) Pixels[row + px] = color;
            }
        }

        public void FillRectAlpha(int x, int y, int w, int h, int r, int g, int b, int alpha)
        {
            int x0 = x < 0 ? 0 : x;
            int y0 = y < 0 ? 0 : y;
            int x1 = x + w > Width ? Width : x + w;
            int y1 = y + h > Height ? Height : y + h;
            for (int py = y0; py < y1; py++)
            {
                for (int px = x0; px < x1; px++) BlendPixel(px, py, r, g, b, alpha);
            }
        }

        public void DrawRect(int x, int y, int w, int h, int color)
        {
            if (w <= 0 || h <= 0) return;
            FillRect(x, y, w, 1, color);
            FillRect(x, y + h - 1, w, 1, color);
            FillRect(x, y, 1, h, color);
            FillRect(x + w - 1, y, 1, h, color);
        }

        // Draws a classic pixel-art beveled tavern wood/brass frame.
        public void DrawBevelPanel(int x, int y, int w, int h, int fill, int outerBorder, int topLight, int bottomDark)
        {
            FillRect(x, y, w, h, fill);
            DrawRect(x, y, w, h, outerBorder);
            if (w > 2 && h > 2)
            {
                FillRect(x + 1, y + 1, w - 2, 1, topLight);
                FillRect(x + 1, y + 1, 1, h - 2, topLight);
                FillRect(x + 1, y + h - 2, w - 2, 1, bottomDark);
                FillRect(x + w - 2, y + 1, 1, h - 2, bottomDark);
            }
        }

        // Draws subtle horizontal tavern oak-plank texture.
        public void FillWoodPlanks(int x, int y, int w, int h, int baseCol, int grainDark, int grainLight, int plankHeight)
        {
            FillRect(x, y, w, h, baseCol);
            int x0 = x < 0 ? 0 : x;
            int y0 = y < 0 ? 0 : y;
            int x1 = x + w > Width ? Width : x + w;
            int y1 = y + h > Height ? Height : y + h;

            for (int py = y0; py < y1; py++)
            {
                int localY = py - y;
                int row = py * Width;
                int mod = localY % plankHeight;
                if (mod == 0)
                {
                    for (int px = x0; px < x1; px++) Pixels[row + px] = grainDark;
                }
                else if (mod == 1)
                {
                    for (int px = x0; px < x1; px++) Pixels[row + px] = grainLight;
                }
                else
                {
                    // Deterministic pixel wood grain knots & vertical plank seams
                    int plankIdx = localY / plankHeight;
                    int seamOffset = ((plankIdx * 47) % 90) + 35;
                    for (int px = x0; px < x1; px++)
                    {
                        if (((px - x + seamOffset) % 110) == 0)
                        {
                            Pixels[row + px] = grainDark;
                        }
                        else if ((((px * 13 + py * 29 + plankIdx * 7) & 31) == 0) && mod > 2)
                        {
                            Pixels[row + px] = grainDark;
                        }
                    }
                }
            }
        }

        public void DrawSprite(string[] rows, Dictionary<char, int> palette, int dx, int dy, int scale)
        {
            if (rows == null || palette == null) return;
            for (int r = 0; r < rows.Length; r++)
            {
                string line = rows[r];
                for (int c = 0; c < line.Length; c++)
                {
                    char ch = line[c];
                    if (ch == '.' || ch == ' ') continue;
                    int col;
                    if (!palette.TryGetValue(ch, out col)) continue;
                    if (scale <= 1) SetPixel(dx + c, dy + r, col);
                    else FillRect(dx + c * scale, dy + r * scale, scale, scale, col);
                }
            }
        }

        public void Dispose()
        {
            if (Bitmap != null) Bitmap.Dispose();
            if (_handle.IsAllocated) _handle.Free();
        }
    }

    /// <summary>
    /// Built-in crisp 5x7 pixel bitmap font and hand-crafted 8-bit tavern sprites.
    /// Zero system font dependencies, zero external image assets.
    /// </summary>
    internal static class PixelAssets
    {
        // Warm Travellers Rest medieval tavern palette
        public static readonly int WoodDeepest = PixelBuffer.Rgb(24, 15, 10);
        public static readonly int WoodDark = PixelBuffer.Rgb(38, 24, 15);
        public static readonly int WoodMid = PixelBuffer.Rgb(58, 37, 22);
        public static readonly int WoodLight = PixelBuffer.Rgb(84, 54, 32);
        public static readonly int WoodHighlight = PixelBuffer.Rgb(118, 78, 44);
        public static readonly int PanelBg = PixelBuffer.Rgb(30, 19, 12);
        public static readonly int PanelInset = PixelBuffer.Rgb(20, 13, 8);

        public static readonly int BrassDark = PixelBuffer.Rgb(124, 84, 28);
        public static readonly int BrassMid = PixelBuffer.Rgb(186, 134, 46);
        public static readonly int GoldBright = PixelBuffer.Rgb(250, 210, 96);
        public static readonly int GoldPale = PixelBuffer.Rgb(255, 236, 168);

        public static readonly int CreamText = PixelBuffer.Rgb(242, 226, 196);
        public static readonly int MutedText = PixelBuffer.Rgb(166, 144, 114);
        public static readonly int ShadowBlack = PixelBuffer.Rgb(12, 7, 4);

        public static readonly int GreenBright = PixelBuffer.Rgb(106, 228, 112);
        public static readonly int GreenDark = PixelBuffer.Rgb(34, 92, 42);
        public static readonly int CyanBright = PixelBuffer.Rgb(106, 214, 242);
        public static readonly int AmberBright = PixelBuffer.Rgb(255, 178, 56);
        public static readonly int RedBright = PixelBuffer.Rgb(236, 94, 82);
        public static readonly int RedDark = PixelBuffer.Rgb(118, 34, 30);

        // ============================================================
        // 5x7 CRISP BITMAP FONT (each byte = 5-bit row, MSB at bit 4)
        // ============================================================
        private static readonly Dictionary<char, byte[]> Glyphs = BuildGlyphs();

        private static Dictionary<char, byte[]> BuildGlyphs()
        {
            Dictionary<char, byte[]> g = new Dictionary<char, byte[]>();
            g[' '] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00 };
            g['!'] = new byte[] { 0x04, 0x04, 0x04, 0x04, 0x04, 0x00, 0x04 };
            g['"'] = new byte[] { 0x0A, 0x0A, 0x00, 0x00, 0x00, 0x00, 0x00 };
            g['#'] = new byte[] { 0x0A, 0x1F, 0x0A, 0x0A, 0x1F, 0x0A, 0x00 };
            g['$'] = new byte[] { 0x04, 0x0F, 0x14, 0x0E, 0x05, 0x1E, 0x04 };
            g['%'] = new byte[] { 0x18, 0x19, 0x02, 0x04, 0x08, 0x13, 0x03 };
            g['&'] = new byte[] { 0x0C, 0x12, 0x14, 0x08, 0x15, 0x12, 0x0D };
            g['\''] = new byte[] { 0x04, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00 };
            g['('] = new byte[] { 0x02, 0x04, 0x08, 0x08, 0x08, 0x04, 0x02 };
            g[')'] = new byte[] { 0x08, 0x04, 0x02, 0x02, 0x02, 0x04, 0x08 };
            g['*'] = new byte[] { 0x00, 0x0A, 0x04, 0x1F, 0x04, 0x0A, 0x00 };
            g['+'] = new byte[] { 0x00, 0x04, 0x04, 0x1F, 0x04, 0x04, 0x00 };
            g[','] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x04, 0x04, 0x08 };
            g['-'] = new byte[] { 0x00, 0x00, 0x00, 0x1F, 0x00, 0x00, 0x00 };
            g['.'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x0C, 0x0C };
            g['/'] = new byte[] { 0x01, 0x02, 0x02, 0x04, 0x08, 0x08, 0x10 };

            g['0'] = new byte[] { 0x0E, 0x11, 0x13, 0x15, 0x19, 0x11, 0x0E };
            g['1'] = new byte[] { 0x04, 0x0C, 0x04, 0x04, 0x04, 0x04, 0x0E };
            g['2'] = new byte[] { 0x0E, 0x11, 0x01, 0x02, 0x04, 0x08, 0x1F };
            g['3'] = new byte[] { 0x1F, 0x02, 0x04, 0x02, 0x01, 0x11, 0x0E };
            g['4'] = new byte[] { 0x02, 0x06, 0x0A, 0x12, 0x1F, 0x02, 0x02 };
            g['5'] = new byte[] { 0x1F, 0x10, 0x1E, 0x01, 0x01, 0x11, 0x0E };
            g['6'] = new byte[] { 0x06, 0x08, 0x10, 0x1E, 0x11, 0x11, 0x0E };
            g['7'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x08, 0x08 };
            g['8'] = new byte[] { 0x0E, 0x11, 0x11, 0x0E, 0x11, 0x11, 0x0E };
            g['9'] = new byte[] { 0x0E, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C };

            g[':'] = new byte[] { 0x00, 0x0C, 0x0C, 0x00, 0x0C, 0x0C, 0x00 };
            g[';'] = new byte[] { 0x00, 0x04, 0x04, 0x00, 0x04, 0x04, 0x08 };
            g['<'] = new byte[] { 0x02, 0x04, 0x08, 0x10, 0x08, 0x04, 0x02 };
            g['='] = new byte[] { 0x00, 0x00, 0x1F, 0x00, 0x1F, 0x00, 0x00 };
            g['>'] = new byte[] { 0x08, 0x04, 0x02, 0x01, 0x02, 0x04, 0x08 };
            g['?'] = new byte[] { 0x0E, 0x11, 0x01, 0x02, 0x04, 0x00, 0x04 };
            g['@'] = new byte[] { 0x0E, 0x11, 0x17, 0x15, 0x17, 0x10, 0x0E };

            g['A'] = new byte[] { 0x0E, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 };
            g['B'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x11, 0x11, 0x1E };
            g['C'] = new byte[] { 0x0E, 0x11, 0x10, 0x10, 0x10, 0x11, 0x0E };
            g['D'] = new byte[] { 0x1C, 0x12, 0x11, 0x11, 0x11, 0x12, 0x1C };
            g['E'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x1F };
            g['F'] = new byte[] { 0x1F, 0x10, 0x10, 0x1E, 0x10, 0x10, 0x10 };
            g['G'] = new byte[] { 0x0E, 0x11, 0x10, 0x17, 0x11, 0x11, 0x0F };
            g['H'] = new byte[] { 0x11, 0x11, 0x11, 0x1F, 0x11, 0x11, 0x11 };
            g['I'] = new byte[] { 0x0E, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E };
            g['J'] = new byte[] { 0x07, 0x02, 0x02, 0x02, 0x02, 0x12, 0x0C };
            g['K'] = new byte[] { 0x11, 0x12, 0x14, 0x18, 0x14, 0x12, 0x11 };
            g['L'] = new byte[] { 0x10, 0x10, 0x10, 0x10, 0x10, 0x10, 0x1F };
            g['M'] = new byte[] { 0x11, 0x1B, 0x15, 0x15, 0x11, 0x11, 0x11 };
            g['N'] = new byte[] { 0x11, 0x11, 0x19, 0x15, 0x13, 0x11, 0x11 };
            g['O'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E };
            g['P'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10, 0x10 };
            g['Q'] = new byte[] { 0x0E, 0x11, 0x11, 0x11, 0x15, 0x12, 0x0D };
            g['R'] = new byte[] { 0x1E, 0x11, 0x11, 0x1E, 0x14, 0x12, 0x11 };
            g['S'] = new byte[] { 0x0F, 0x10, 0x10, 0x0E, 0x01, 0x01, 0x1E };
            g['T'] = new byte[] { 0x1F, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 };
            g['U'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x11, 0x0E };
            g['V'] = new byte[] { 0x11, 0x11, 0x11, 0x11, 0x11, 0x0A, 0x04 };
            g['W'] = new byte[] { 0x11, 0x11, 0x11, 0x15, 0x15, 0x1B, 0x11 };
            g['X'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x0A, 0x11, 0x11 };
            g['Y'] = new byte[] { 0x11, 0x11, 0x0A, 0x04, 0x04, 0x04, 0x04 };
            g['Z'] = new byte[] { 0x1F, 0x01, 0x02, 0x04, 0x08, 0x10, 0x1F };

            g['['] = new byte[] { 0x0E, 0x08, 0x08, 0x08, 0x08, 0x08, 0x0E };
            g['\\'] = new byte[] { 0x10, 0x08, 0x08, 0x04, 0x02, 0x02, 0x01 };
            g[']'] = new byte[] { 0x0E, 0x02, 0x02, 0x02, 0x02, 0x02, 0x0E };
            g['^'] = new byte[] { 0x04, 0x0A, 0x11, 0x00, 0x00, 0x00, 0x00 };
            g['_'] = new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x1F };
            g['|'] = new byte[] { 0x04, 0x04, 0x04, 0x04, 0x04, 0x04, 0x04 };
            g['~'] = new byte[] { 0x00, 0x08, 0x15, 0x02, 0x00, 0x00, 0x00 };

            // Lowercase glyphs (clean pixel x-height)
            g['a'] = new byte[] { 0x00, 0x00, 0x0E, 0x01, 0x0F, 0x11, 0x0F };
            g['b'] = new byte[] { 0x10, 0x10, 0x1E, 0x11, 0x11, 0x11, 0x1E };
            g['c'] = new byte[] { 0x00, 0x00, 0x0E, 0x10, 0x10, 0x11, 0x0E };
            g['d'] = new byte[] { 0x01, 0x01, 0x0F, 0x11, 0x11, 0x11, 0x0F };
            g['e'] = new byte[] { 0x00, 0x00, 0x0E, 0x11, 0x1F, 0x10, 0x0E };
            g['f'] = new byte[] { 0x06, 0x08, 0x1E, 0x08, 0x08, 0x08, 0x08 };
            g['g'] = new byte[] { 0x00, 0x0F, 0x11, 0x11, 0x0F, 0x01, 0x0E };
            g['h'] = new byte[] { 0x10, 0x10, 0x1E, 0x11, 0x11, 0x11, 0x11 };
            g['i'] = new byte[] { 0x04, 0x00, 0x0C, 0x04, 0x04, 0x04, 0x0E };
            g['j'] = new byte[] { 0x02, 0x00, 0x06, 0x02, 0x02, 0x12, 0x0C };
            g['k'] = new byte[] { 0x10, 0x10, 0x12, 0x14, 0x18, 0x14, 0x12 };
            g['l'] = new byte[] { 0x0C, 0x04, 0x04, 0x04, 0x04, 0x04, 0x0E };
            g['m'] = new byte[] { 0x00, 0x00, 0x1A, 0x15, 0x15, 0x15, 0x11 };
            g['n'] = new byte[] { 0x00, 0x00, 0x1E, 0x11, 0x11, 0x11, 0x11 };
            g['o'] = new byte[] { 0x00, 0x00, 0x0E, 0x11, 0x11, 0x11, 0x0E };
            g['p'] = new byte[] { 0x00, 0x1E, 0x11, 0x11, 0x1E, 0x10, 0x10 };
            g['q'] = new byte[] { 0x00, 0x0F, 0x11, 0x11, 0x0F, 0x01, 0x01 };
            g['r'] = new byte[] { 0x00, 0x00, 0x16, 0x19, 0x10, 0x10, 0x10 };
            g['s'] = new byte[] { 0x00, 0x00, 0x0F, 0x10, 0x0E, 0x01, 0x1E };
            g['t'] = new byte[] { 0x08, 0x08, 0x1E, 0x08, 0x08, 0x09, 0x06 };
            g['u'] = new byte[] { 0x00, 0x00, 0x11, 0x11, 0x11, 0x11, 0x0F };
            g['v'] = new byte[] { 0x00, 0x00, 0x11, 0x11, 0x11, 0x0A, 0x04 };
            g['w'] = new byte[] { 0x00, 0x00, 0x11, 0x15, 0x15, 0x15, 0x0A };
            g['x'] = new byte[] { 0x00, 0x00, 0x11, 0x0A, 0x04, 0x0A, 0x11 };
            g['y'] = new byte[] { 0x00, 0x11, 0x11, 0x0F, 0x01, 0x02, 0x0C };
            g['z'] = new byte[] { 0x00, 0x00, 0x1F, 0x02, 0x04, 0x08, 0x1F };

            // Special retro symbols
            g['\u266A'] = new byte[] { 0x04, 0x06, 0x05, 0x04, 0x0C, 0x1C, 0x0C }; // musical note
            g['\u2192'] = new byte[] { 0x00, 0x04, 0x02, 0x1F, 0x02, 0x04, 0x00 }; // right arrow
            return g;
        }

        public static int MeasureText(string text, int scale)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            return (text.Length * 6 - 1) * scale;
        }

        public static void DrawText(PixelBuffer fb, string text, int x, int y, int color, int scale, bool shadow)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (shadow)
            {
                DrawTextCore(fb, text, x + scale, y + scale, ShadowBlack, scale);
            }
            DrawTextCore(fb, text, x, y, color, scale);
        }

        public static void DrawTextClipped(PixelBuffer fb, string text, int x, int y, int clipX, int clipW, int color, int scale, bool shadow)
        {
            if (string.IsNullOrEmpty(text)) return;
            int minX = clipX;
            int maxX = clipX + clipW;
            int cursor = x;
            for (int i = 0; i < text.Length; i++)
            {
                int charW = 5 * scale;
                if (cursor + charW >= minX && cursor < maxX)
                {
                    byte[] rows;
                    if (!Glyphs.TryGetValue(text[i], out rows)) rows = Glyphs['?'];
                    for (int r = 0; r < 7; r++)
                    {
                        byte bits = rows[r];
                        for (int c = 0; c < 5; c++)
                        {
                            if (((bits >> (4 - c)) & 1) == 0) continue;
                            int px = cursor + c * scale;
                            int py = y + r * scale;
                            if (shadow && px + scale >= minX && px + scale < maxX)
                            {
                                fb.FillRect(px + scale, py + scale, scale, scale, ShadowBlack);
                            }
                            if (px >= minX && px + scale <= maxX)
                            {
                                fb.FillRect(px, py, scale, scale, color);
                            }
                        }
                    }
                }
                cursor += 6 * scale;
            }
        }

        private static void DrawTextCore(PixelBuffer fb, string text, int x, int y, int color, int scale)
        {
            int cursor = x;
            for (int i = 0; i < text.Length; i++)
            {
                byte[] rows;
                if (!Glyphs.TryGetValue(text[i], out rows))
                {
                    if (!Glyphs.TryGetValue(char.ToUpperInvariant(text[i]), out rows))
                    {
                        rows = Glyphs['?'];
                    }
                }
                for (int r = 0; r < 7; r++)
                {
                    byte bits = rows[r];
                    if (bits == 0) continue;
                    for (int c = 0; c < 5; c++)
                    {
                        if (((bits >> (4 - c)) & 1) != 0)
                        {
                            if (scale == 1) fb.SetPixel(cursor + c, y + r, color);
                            else fb.FillRect(cursor + c * scale, y + r * scale, scale, scale, color);
                        }
                    }
                }
                cursor += 6 * scale;
            }
        }

        // ============================================================
        // 8-BIT TAVERN PIXEL ART SPRITES
        // ============================================================

        public static readonly Dictionary<char, int> TavernPalette = new Dictionary<char, int>
        {
            { 'k', PixelBuffer.Rgb(18, 11, 7) },     // outline dark
            { 'w', PixelBuffer.Rgb(248, 244, 232) }, // bright foam
            { 'c', PixelBuffer.Rgb(220, 206, 178) }, // shaded foam
            { 'y', PixelBuffer.Rgb(255, 224, 96) },  // bright gold / flame core
            { 'g', PixelBuffer.Rgb(218, 158, 44) },  // brass / ale gold
            { 'a', PixelBuffer.Rgb(176, 108, 26) },  // amber ale
            { 'o', PixelBuffer.Rgb(138, 82, 36) },   // oak wood light
            { 'b', PixelBuffer.Rgb(94, 54, 24) },    // oak wood mid
            { 'd', PixelBuffer.Rgb(62, 34, 15) },    // oak wood dark
            { 's', PixelBuffer.Rgb(132, 128, 122) }, // stone light
            { 'm', PixelBuffer.Rgb(88, 84, 80) },    // stone mid
            { 'n', PixelBuffer.Rgb(54, 50, 48) },    // stone dark
            { 'f', PixelBuffer.Rgb(255, 134, 34) },  // flame orange
            { 'r', PixelBuffer.Rgb(212, 54, 32) },   // flame red
            { 'e', PixelBuffer.Rgb(98, 230, 120) },  // emerald potion/check
            { 't', PixelBuffer.Rgb(42, 146, 72) },   // emerald dark
            { 'p', PixelBuffer.Rgb(166, 98, 244) },  // arcane purple
            { 'v', PixelBuffer.Rgb(104, 48, 180) },  // arcane dark
            { 'i', PixelBuffer.Rgb(164, 174, 188) }, // iron/steel light
            { 'j', PixelBuffer.Rgb(98, 108, 122) }   // iron/steel dark
        };

        // 16x16 Foaming Tavern Mug (4 animated frames)
        public static readonly string[][] MugFrames = new string[][]
        {
            new string[] {
                "....ww..www.....",
                "...wwwwwwwww....",
                "..wwcwwwwwwcw...",
                "..kgggggggggk...",
                "..kgygaaaagdkkk.",
                "..kgygaaaagdk.k.",
                "..kgygbbbbgdk.k.",
                "..kgygaaaagdk.k.",
                "..kgygaaaagdk.k.",
                "..kgygaaaagdk.k.",
                "..kgggggggggkkk.",
                "..kgygbbbbgdk...",
                "..kgygbbbbgdk...",
                "..kgggggggggk...",
                "...kkkkkkkkk....",
                "................"
            },
            new string[] {
                "...www..ww..y...",
                "..wwwwwwwwww....",
                "..wcwwwwwwcww...",
                "..kgggggggggk...",
                "..kgygaaaagdkkk.",
                "..kgygaaaagdk.k.",
                "..kgygbbbbgdk.k.",
                "..kgygaaaagdk.k.",
                "..kgygaaaagdk.k.",
                "..kgygaaaagdk.k.",
                "..kgggggggggkkk.",
                "..kgygbbbbgdk...",
                "..kgygbbbbgdk...",
                "..kgggggggggk...",
                "...kkkkkkkkk....",
                "................"
            },
            new string[] {
                "..y..wwwwww.....",
                "...wwwwwwwww....",
                "..wwcwwwwcwww...",
                "..kgggggggggk...",
                "..kgygaaaagdkkk.",
                "..kgygaaaagdk.k.",
                "..kgygbbbbgdk.k.",
                "..kgygaaaagdk.k.",
                "..kgygaaaagdk.k.",
                "..kgygaaaagdk.k.",
                "..kgggggggggkkk.",
                "..kgygbbbbgdk...",
                "..kgygbbbbgdk...",
                "..kgggggggggk...",
                "...kkkkkkkkk....",
                "................"
            },
            new string[] {
                "....wwww.ww.....",
                "..wwwwwwwwww....",
                "..wcwwwwwwcwk...",
                "..kgggggggggk...",
                "..kgygaaaagdkkk.",
                "..kgygaaaagdk.k.",
                "..kgygbbbbgdk.k.",
                "..kgygaaaagdk.k.",
                "..kgygaaaagdk.k.",
                "..kgygaaaagdk.k.",
                "..kgggggggggkkk.",
                "..kgygbbbbgdk...",
                "..kgygbbbbgdk...",
                "..kgggggggggk...",
                "...kkkkkkkkk....",
                "................"
            }
        };

        // 20x16 Cozy Stone Tavern Hearth (4 animated flame frames)
        public static readonly string[][] HearthFrames = new string[][]
        {
            new string[] {
                "kkkkkkkkkkkkkkkkkkkk",
                "kssmmssmmssmmssmmssk",
                "kmmmmnmmmmnmmmmnmmmk",
                "kssmmkkkkkkkkkkmmssk",
                "kmmmk..........kmmmk",
                "kssmk....rf....kssmk",
                "kmmmk...rffy...kmmmk",
                "kssmk..rfyyfr..kssmk",
                "kmmmk..rfyyfr..kmmmk",
                "kssmk.rfyyyyfr.kssmk",
                "kmmmk.rfywwyfr.kmmmk",
                "kssmk.kbbbbbbk.kssmk",
                "kmmmk.kdododdk.kmmmk",
                "kssmkkkkkkkkkkkkmssk",
                "kmmmmnmmmmnmmmmnmmmk",
                "kkkkkkkkkkkkkkkkkkkk"
            },
            new string[] {
                "kkkkkkkkkkkkkkkkkkkk",
                "kssmmssmmssmmssmmssk",
                "kmmmmnmmmmnmmmmnmmmk",
                "kssmmkkkkkkkkkkmmssk",
                "kmmmk.....r....kmmmk",
                "kssmk...rff....kssmk",
                "kmmmk...ffyr...kmmmk",
                "kssmk..rfyyf...kssmk",
                "kmmmk.rrfyyffr.kmmmk",
                "kssmk.rfyyyyfr.kssmk",
                "kmmmk.rfywwyfr.kmmmk",
                "kssmk.kbbbbbbk.kssmk",
                "kmmmk.kdododdk.kmmmk",
                "kssmkkkkkkkkkkkkmssk",
                "kmmmmnmmmmnmmmmnmmmk",
                "kkkkkkkkkkkkkkkkkkkk"
            },
            new string[] {
                "kkkkkkkkkkkkkkkkkkkk",
                "kssmmssmmssmmssmmssk",
                "kmmmmnmmmmnmmmmnmmmk",
                "kssmmkkkkkkkkkkmmssk",
                "kmmmk....r.....kmmmk",
                "kssmk....ffr...kssmk",
                "kmmmk..rfyyfr..kmmmk",
                "kssmk..fyyyyf..kssmk",
                "kmmmk.rfyyyyfr.kmmmk",
                "kssmk.rfywwyfr.kssmk",
                "kmmmk.rfywwyfr.kmmmk",
                "kssmk.kbbbbbbk.kssmk",
                "kmmmk.kdododdk.kmmmk",
                "kssmkkkkkkkkkkkkmssk",
                "kmmmmnmmmmnmmmmnmmmk",
                "kkkkkkkkkkkkkkkkkkkk"
            },
            new string[] {
                "kkkkkkkkkkkkkkkkkkkk",
                "kssmmssmmssmmssmmssk",
                "kmmmmnmmmmnmmmmnmmmk",
                "kssmmkkkkkkkkkkmmssk",
                "kmmmk..........kmmmk",
                "kssmk...r..r...kssmk",
                "kmmmk..rfffr...kmmmk",
                "kssmk..rfyyfr..kssmk",
                "kmmmk.rfyyyyfr.kmmmk",
                "kssmk.rfywwyfr.kssmk",
                "kmmmk.rfyyyyfr.kmmmk",
                "kssmk.kbbbbbbk.kssmk",
                "kmmmk.kdododdk.kmmmk",
                "kssmkkkkkkkkkkkkmssk",
                "kmmmmnmmmmnmmmmnmmmk",
                "kkkkkkkkkkkkkkkkkkkk"
            }
        };

        // 9x9 Mod Icons for each of the 5 plugins
        public static readonly string[][] ModIcons = new string[][]
        {
            // 0: TRTracker (F1) - Golden Coin
            new string[] {
                "..kkkkk..",
                ".kgyyygk.",
                "kgyygyygk",
                "kgygggygk",
                "kgyygyygk",
                "kgyygyygk",
                "kggyygggk",
                ".kgggggk.",
                "..kkkkk.."
            },
            // 1: TRBarrels (F2) - Oak Aging Barrel
            new string[] {
                "..kkkkk..",
                ".kioooik.",
                "kiiiiiiik",
                "koobobdok",
                "koobobdok",
                "koobobdok",
                "kiiiiiiik",
                ".kiddbik.",
                "..kkkkk.."
            },
            // 2: TRBar (F3) - Frothy Mug
            new string[] {
                ".wwwww...",
                ".kgggk...",
                ".kgygkkk.",
                ".kgygk.k.",
                ".kgygk.k.",
                ".kgygkkk.",
                ".kgygk...",
                ".kgggk...",
                "..kkk...."
            },
            // 3: TRStats (F4) - Arcane Potion
            new string[] {
                "...kkk...",
                "...kok...",
                "...kik...",
                "..kipik..",
                ".kppwppk.",
                "kppvvpppk",
                "kpvvvvppk",
                ".kvvvvvk.",
                "..kkkkk.."
            },
            // 4: TRAutoloader (F5) - Brass Gear
            new string[] {
                "...kkk...",
                ".kkgygkk.",
                ".kgyyygk.",
                "kgyk.kygk",
                "kgy...ygk",
                "kgyk.kygk",
                ".kgyyygk.",
                ".kkgygkk.",
                "...kkk..."
            }
        };

        // 7x7 Title bar speaker icons (high-contrast cream speaker + gold waves / red mute X)
        public static readonly string[] SpeakerOnIcon = new string[]
        {
            "...w.y.",
            "..ww..y",
            "wwww.y.",
            "wwww..y",
            "wwww.y.",
            "..ww..y",
            "...w.y."
        };

        public static readonly string[] SpeakerOffIcon = new string[]
        {
            "...w...",
            "..wwr.r",
            "wwww.r.",
            "wwww.r.",
            "wwwwr.r",
            "..ww...",
            "...w..."
        };
    }
}
