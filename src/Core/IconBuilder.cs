using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using CyberFish.Art;

namespace CyberFish.Core
{
    /// <summary>把矢量图标打包成多尺寸 .ico（各尺寸内嵌 PNG，Vista 以上原生支持）。</summary>
    internal static class IconBuilder
    {
        public static readonly int[] Sizes = new int[] { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

        public static void Build(string path)
        {
            List<byte[]> pngs = new List<byte[]>();

            for (int i = 0; i < Sizes.Length; i++)
            {
                using (Bitmap bmp = IconArt.CreateBitmap(Sizes[i], Theme.NeonBody, Theme.NeonBodyDark,
                           Theme.NeonStripe))
                using (MemoryStream ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    pngs.Add(ms.ToArray());
                }
            }

            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter w = new BinaryWriter(fs))
            {
                w.Write((ushort)0);            // reserved
                w.Write((ushort)1);            // type = icon
                w.Write((ushort)Sizes.Length); // count

                int offset = 6 + 16 * Sizes.Length;
                for (int i = 0; i < Sizes.Length; i++)
                {
                    int s = Sizes[i];
                    w.Write((byte)(s >= 256 ? 0 : s));
                    w.Write((byte)(s >= 256 ? 0 : s));
                    w.Write((byte)0);          // palette
                    w.Write((byte)0);          // reserved
                    w.Write((ushort)1);        // planes
                    w.Write((ushort)32);       // bpp
                    w.Write((uint)pngs[i].Length);
                    w.Write((uint)offset);
                    offset += pngs[i].Length;
                }

                for (int i = 0; i < pngs.Count; i++)
                {
                    w.Write(pngs[i]);
                }
            }
        }
    }
}
