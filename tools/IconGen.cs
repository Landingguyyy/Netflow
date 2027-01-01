using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using NetTraffic.UI;

internal static class IconGen
{
    private static int Main(string[] args)
    {
        string root = args.Length > 0 ? args[0] : Directory.GetCurrentDirectory();
        string assets = Path.Combine(root, "assets");
        Directory.CreateDirectory(assets);

        int[] sizes = { 16, 24, 32, 48, 64, 256 };
        List<byte[]> frames = new List<byte[]>();
        foreach (int size in sizes)
        {
            using (Bitmap bmp = IconArt.Render(size, true, false))
            using (MemoryStream ms = new MemoryStream())
            {
                bmp.Save(ms, ImageFormat.Png);
                frames.Add(ms.ToArray());
                if (size == 256)
                {
                    bmp.Save(Path.Combine(assets, "netflow.png"), ImageFormat.Png);
                    string docs = Path.Combine(root, "docs");
                    Directory.CreateDirectory(docs);
                    bmp.Save(Path.Combine(docs, "netflow-icon.png"), ImageFormat.Png);
                }
            }
        }

        string icoPath = Path.Combine(assets, "netflow.ico");
        using (FileStream fs = new FileStream(icoPath, FileMode.Create, FileAccess.Write))
        using (BinaryWriter bw = new BinaryWriter(fs))
        {
            bw.Write((short)0);            // reserved
            bw.Write((short)1);            // type: icon
            bw.Write((short)sizes.Length); // count
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                int s = sizes[i];
                bw.Write((byte)(s >= 256 ? 0 : s));
                bw.Write((byte)(s >= 256 ? 0 : s));
                bw.Write((byte)0);        // palette count
                bw.Write((byte)0);        // reserved
                bw.Write((short)1);       // planes
                bw.Write((short)32);      // bpp
                bw.Write(frames[i].Length);
                bw.Write(offset);
                offset += frames[i].Length;
            }
            foreach (byte[] frame in frames)
            {
                bw.Write(frame);
            }
        }
        Console.WriteLine("Generated " + icoPath);
        return 0;
    }
}
