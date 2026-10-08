using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Harness;

/// <summary>Writes the test PDFs. Plain PDF 1.4, uncompressed, optionally RC4-40 encrypted (standard handler, R2).</summary>
internal static class Gen
{
    private static readonly byte[] Pad =
    {
        0x28, 0xBF, 0x4E, 0x5E, 0x4E, 0x75, 0x8A, 0x41, 0x64, 0x00, 0x4E, 0x56, 0xFF, 0xFA, 0x01, 0x08,
        0x2E, 0x2E, 0x00, 0xB6, 0xD0, 0x68, 0x3E, 0x80, 0x2F, 0x0C, 0xA9, 0xFE, 0x64, 0x53, 0x69, 0x7A,
    };

    public static void All(string dir)
    {
        Directory.CreateDirectory(dir);
        (double, double, int)[] mixed = { (612, 792, 0), (595, 842, 0), (792, 612, 0) };
        Pdf(Path.Combine(dir, "one.pdf"), 1, _ => (612, 792, 0));
        Pdf(Path.Combine(dir, "s3.pdf"), 3, i => mixed[i % 3]);
        Pdf(Path.Combine(dir, "s60.pdf"), 60, i => (mixed[i % 3].Item1, mixed[i % 3].Item2, i % 4 == 3 ? 90 : 0));
        Pdf(Path.Combine(dir, "s500.pdf"), 500, _ => (612, 792, 0));
        Pdf(Path.Combine(dir, "s5000.pdf"), 5000, _ => (612, 792, 0));
        Pdf(Path.Combine(dir, "a4x200.pdf"), 200, _ => (595.276, 841.89, 0));
        Pdf(Path.Combine(dir, "poster.pdf"), 2, i => i == 0 ? (5000, 5000, 0) : (612, 792, 0));
        Pdf(Path.Combine(dir, "huge.pdf"), 1, _ => (14400, 14400, 0));
        Pdf(Path.Combine(dir, "tiny.pdf"), 2, _ => (72, 72, 0));
        Pdf(Path.Combine(dir, "wide-narrow.pdf"), 4, i => i % 2 == 0 ? (1600, 400, 0) : (200, 900, 0));
        Pdf(Path.Combine(dir, "nopages.pdf"), 0, _ => (612, 792, 0));
        Bomb(Path.Combine(dir, "tree14.pdf"), 14);
        Bomb(Path.Combine(dir, "tree17.pdf"), 17);
        Scan(Path.Combine(dir, "scan.pdf"), 3);
        Bomb(Path.Combine(dir, "tree15.pdf"), 15);
        Pdf(Path.Combine(dir, "text.pdf"), 3, _ => (612, 792, 0), text: true);
        Pdf(Path.Combine(dir, "rot.pdf"), 4, i => (612, 792, i * 90), text: true);
        Pdf(Path.Combine(dir, "crop.pdf"), 4, i => (612, 792, i * 90), extra: _ => "/CropBox [50 100 500 700]", text: true);
        Pdf(Path.Combine(dir, "userunit.pdf"), 1, _ => (612, 792, 0), extra: _ => "/UserUnit 2", text: true);
        Pdf(Path.Combine(dir, "origin.pdf"), 2, i => (612, 792, i * 90), extra: _ => "/MediaBox [-100 -50 512 742]", text: true);
        Pdf(Path.Combine(dir, "enc-user.pdf"), 3, i => mixed[i % 3], userPw: "secret", encrypt: true);
        Pdf(Path.Combine(dir, "enc-owner.pdf"), 3, i => mixed[i % 3], userPw: "", encrypt: true);
        string z48 = new string('0', 96), z32 = new string('0', 64), z16 = new string('0', 32);
        Pdf(Path.Combine(dir, "enc-aes256.pdf"), 3, i => mixed[i % 3], fakeEncrypt: $"<< /Filter /Standard /V 5 /R 6 /Length 256 /CF << /StdCF << /CFM /AESV3 /AuthEvent /DocOpen /Length 32 >> >> /StmF /StdCF /StrF /StdCF /O <{z48}> /U <{z48}> /OE <{z32}> /UE <{z32}> /Perms <{z16}> /P -4 >>");
        Pdf(Path.Combine(dir, "enc-unknown.pdf"), 3, i => mixed[i % 3], fakeEncrypt: "<< /Filter /SomeoneElses /V 4 >>");
        File.WriteAllBytes(Path.Combine(dir, "zero.pdf"), Array.Empty<byte>());
        File.WriteAllText(Path.Combine(dir, "garbage.pdf"), "This is not a PDF. " + new string('x', 5000));
        byte[] s60 = File.ReadAllBytes(Path.Combine(dir, "s60.pdf"));
        File.WriteAllBytes(Path.Combine(dir, "trunc.pdf"), s60.AsSpan(0, s60.Length / 2).ToArray());
        File.WriteAllBytes(Path.Combine(dir, "header-only.pdf"), Encoding.ASCII.GetBytes("%PDF-1.4\n"));
        File.Copy(Path.Combine(dir, "s3.pdf"), Path.Combine(dir, "héllo wörld — 日本語.pdf"), true);
        string deep = dir;
        while (deep.Length < 300) deep = Path.Combine(deep, "a-rather-long-folder-name-for-the-long-path-test");
        try
        {
            Directory.CreateDirectory(deep);
            File.Copy(Path.Combine(dir, "s3.pdf"), Path.Combine(deep, "long.pdf"), true);
            File.WriteAllText(Path.Combine(dir, "longpath.txt"), Path.Combine(deep, "long.pdf"));
        }
        catch (Exception ex) { Console.WriteLine("long path not created: " + ex.Message); }
        Console.WriteLine("generated test PDFs in " + dir);
    }

    public static void Pdf(string path, int n, Func<int, (double w, double h, int rot)> page, string userPw = "", string ownerPw = "owner", bool encrypt = false, Func<int, string>? extra = null, bool text = false, string? fakeEncrypt = null)
    {
        byte[] id = MD5.HashData(Encoding.ASCII.GetBytes(Path.GetFileName(path)));
        byte[] key = Array.Empty<byte>(), o = Array.Empty<byte>(), u = Array.Empty<byte>();
        const int perms = -4;
        if (encrypt)
        {
            o = Rc4(MD5.HashData(PadPw(ownerPw)).AsSpan(0, 5).ToArray(), PadPw(userPw));
            var ms0 = new MemoryStream();
            ms0.Write(PadPw(userPw)); ms0.Write(o); ms0.Write(BitConverter.GetBytes(perms)); ms0.Write(id);
            key = MD5.HashData(ms0.ToArray()).AsSpan(0, 5).ToArray();
            u = Rc4(key, Pad);
        }

        int total = 3 + 2 * n + (encrypt || fakeEncrypt != null ? 1 : 0);
        var objs = new byte[total + 1][];
        var kids = new StringBuilder();
        objs[1] = A("<< /Type /Catalog /Pages 2 0 R >>");
        objs[3] = A("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        for (int i = 0; i < n; i++)
        {
            int pnum = 4 + 2 * i, cnum = 5 + 2 * i;
            var (w, h, rot) = page(i);
            kids.Append(pnum).Append(" 0 R ");
            var sb = new StringBuilder();
            sb.Append($"BT /F1 36 Tf 72 {N(h - 100)} Td (Page {i + 1} of {n}  {N(w)}x{N(h)}{(rot != 0 ? " R" + rot : "")}) Tj ET\n");
            sb.Append($"BT /F1 12 Tf 72 {N(h - 130)} Td (The quick brown fox jumps over the lazy dog. 0123456789) Tj ET\n");
            sb.Append($"BT /F1 6 Tf 72 {N(h - 150)} Td (Six point text: Hamburgefonstiv 0123456789 il1I|!) Tj ET\n");
            sb.Append($"BT /F1 4 Tf 72 {N(h - 160)} Td (Four point text: Hamburgefonstiv 0123456789 il1I|!) Tj ET\n");
            sb.Append($"0.2 0.4 0.8 RG 4 w 36 36 {N(w - 72)} {N(h - 72)} re S\n");
            sb.Append("0.9 0.5 0.1 rg 72 72 200 120 re f\n");
            sb.Append($"0.1 0.7 0.3 rg {N(w - 200)} 220 120 120 re f\n");
            sb.Append($"0 0 0 RG 0.5 w 72 260 m {N(w - 72)} 260 l S\n");
            for (int k = 0; k < 12; k++) sb.Append($"0 0 0 RG 0.25 w {72 + k * 3} 300 m {72 + k * 3} 360 l S\n");
            // a page full of running text, so that tile edges cut through glyphs wherever they fall
            if (text)
                for (int k = 0; k < 44; k++)
                    sb.Append($"BT /F1 {(k % 4 == 0 ? 14 : 9)} Tf 60 {N(h - 190 - k * 13)} Td (Line {k + 1}: sphinx of black quartz, judge my vow; pack my box with five dozen liquor jugs. WAVE fi fl 1234567890) Tj ET\n");
            byte[] stream = A(sb.ToString());
            if (encrypt) stream = Rc4(ObjKey(key, cnum), stream);
            string ex = extra != null ? " " + extra(i) : "";
            string mb = ex.Contains("/MediaBox") ? "" : $" /MediaBox [0 0 {N(w)} {N(h)}]";
            objs[pnum] = A($"<< /Type /Page /Parent 2 0 R{mb}{(rot != 0 ? " /Rotate " + rot : "")}{ex} /Contents {cnum} 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
            var cs = new MemoryStream();
            cs.Write(A($"<< /Length {stream.Length} >>\nstream\n"));
            cs.Write(stream);
            cs.Write(A("\nendstream"));
            objs[cnum] = cs.ToArray();
        }
        objs[2] = A($"<< /Type /Pages /Kids [ {kids}] /Count {n} >>");
        if (encrypt) objs[total] = A($"<< /Filter /Standard /V 1 /R 2 /O <{Hex(o)}> /U <{Hex(u)}> /P {perms} >>");
        if (fakeEncrypt != null) objs[total] = A(fakeEncrypt);

        using var f = new MemoryStream();
        f.Write(A("%PDF-1.4\n%"));
        f.Write(new byte[] { 0xE2, 0xE3, 0xCF, 0xD3, 0x0A });
        var offs = new long[total + 1];
        for (int k = 1; k <= total; k++)
        {
            offs[k] = f.Position;
            f.Write(A($"{k} 0 obj\n"));
            f.Write(objs[k]);
            f.Write(A("\nendobj\n"));
        }
        long xref = f.Position;
        f.Write(A($"xref\n0 {total + 1}\n0000000000 65535 f \n"));
        for (int k = 1; k <= total; k++) f.Write(A($"{offs[k]:D10} 00000 n \n"));
        f.Write(A($"trailer\n<< /Size {total + 1} /Root 1 0 R /ID [<{Hex(id)}> <{Hex(id)}>]{(encrypt || fakeEncrypt != null ? $" /Encrypt {total} 0 R" : "")} >>\nstartxref\n{xref}\n%%EOF\n"));
        File.WriteAllBytes(path, f.ToArray());
    }

    private static string N(double v) => v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    private static byte[] A(string s) => Encoding.Latin1.GetBytes(s);
    private static string Hex(byte[] b) => Convert.ToHexString(b);

    private static byte[] PadPw(string pw)
    {
        byte[] p = Encoding.Latin1.GetBytes(pw);
        var r = new byte[32];
        int n = Math.Min(32, p.Length);
        Array.Copy(p, r, n);
        Array.Copy(Pad, 0, r, n, 32 - n);
        return r;
    }

    private static byte[] ObjKey(byte[] key, int num)
    {
        var b = new List<byte>(key) { (byte)num, (byte)(num >> 8), (byte)(num >> 16), 0, 0 };
        return MD5.HashData(b.ToArray()).AsSpan(0, Math.Min(key.Length + 5, 16)).ToArray();
    }

    private static byte[] Rc4(byte[] key, byte[] data)
    {
        var s = new byte[256];
        for (int i = 0; i < 256; i++) s[i] = (byte)i;
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + s[i] + key[i % key.Length]) & 255;
            (s[i], s[j]) = (s[j], s[i]);
        }
        var r = new byte[data.Length];
        for (int k = 0, i = 0, j = 0; k < data.Length; k++)
        {
            i = (i + 1) & 255;
            j = (j + s[i]) & 255;
            (s[i], s[j]) = (s[j], s[i]);
            r[k] = (byte)(data[k] ^ s[(s[i] + s[j]) & 255]);
        }
        return r;
    }

    /// <summary>Pages that are one image each, as a scanner makes them: Letter at 300 dpi, 8-bit grey, 8.4 MB a page.</summary>
    public static void Scan(string path, int n)
    {
        const int iw = 2550, ih = 3300;
        int total = 2 + 3 * n;
        var objs = new byte[total + 1][];
        var kids = new StringBuilder();
        objs[1] = A("<< /Type /Catalog /Pages 2 0 R >>");
        for (int i = 0; i < n; i++)
        {
            int pnum = 3 + 3 * i, cnum = pnum + 1, inum = pnum + 2;
            kids.Append(pnum).Append(" 0 R ");
            byte[] content = A("q 612 0 0 792 0 0 cm /Im0 Do Q\n");
            objs[pnum] = A($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents {cnum} 0 R /Resources << /XObject << /Im0 {inum} 0 R >> >> >>");
            objs[cnum] = A($"<< /Length {content.Length} >>\nstream\n{Encoding.Latin1.GetString(content)}\nendstream");
            // paper with rows of dark marks, something like lines of type, and a different rhythm on every page
            var img = new byte[iw * ih];
            for (int y = 0; y < ih; y++)
            {
                bool line = y % 50 > 12 && y % 50 < 34 && y > 300 && y < ih - 300;
                for (int x = 0; x < iw; x++)
                {
                    bool mark = line && x > 250 && x < iw - 250 && ((x * 7 + y / 50 * 131 + i * 17) % 23 < 9);
                    img[y * iw + x] = (byte)(mark ? 30 + (x + y) % 40 : 236 + (x * 3 + y) % 16);
                }
            }
            var s = new MemoryStream();
            s.Write(A($"<< /Type /XObject /Subtype /Image /Width {iw} /Height {ih} /ColorSpace /DeviceGray /BitsPerComponent 8 /Length {img.Length} >>\nstream\n"));
            s.Write(img);
            s.Write(A("\nendstream"));
            objs[inum] = s.ToArray();
        }
        objs[2] = A($"<< /Type /Pages /Kids [ {kids}] /Count {n} >>");
        using var f = new MemoryStream();
        f.Write(A("%PDF-1.4\n"));
        var offs = new long[total + 1];
        for (int k = 1; k <= total; k++)
        {
            offs[k] = f.Position;
            f.Write(A($"{k} 0 obj\n"));
            f.Write(objs[k]);
            f.Write(A("\nendobj\n"));
        }
        long xref = f.Position;
        f.Write(A($"xref\n0 {total + 1}\n0000000000 65535 f \n"));
        for (int k = 1; k <= total; k++) f.Write(A($"{offs[k]:D10} 00000 n \n"));
        f.Write(A($"trailer\n<< /Size {total + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
        File.WriteAllBytes(path, f.ToArray());
    }

    /// <summary>A page tree in which every node lists the node below it twice: 2^levels pages from one page object.</summary>
    public static void Bomb(string path, int levels)
    {
        int total = 5 + levels - 1;
        var objs = new byte[total + 1][];
        int Num(int k) => k == levels ? 2 : 5 + k;
        objs[1] = A("<< /Type /Catalog /Pages 2 0 R >>");
        objs[3] = A("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        byte[] stream = A("BT /F1 36 Tf 72 692 Td (One page, many times) Tj ET\n");
        objs[4] = A($"<< /Type /Page /Parent {Num(1)} 0 R /MediaBox [0 0 612 792] /Contents 5 0 R /Resources << /Font << /F1 3 0 R >> >> >>");
        objs[5] = A($"<< /Length {stream.Length} >>\nstream\n{Encoding.Latin1.GetString(stream)}\nendstream");
        for (int k = 1; k <= levels; k++)
        {
            string kid = k == 1 ? "4 0 R" : Num(k - 1) + " 0 R";
            string parent = k == levels ? "" : $" /Parent {Num(k + 1)} 0 R";
            objs[Num(k)] = A($"<< /Type /Pages /Kids [ {kid} {kid} ] /Count {1 << k}{parent} >>");
        }
        using var f = new MemoryStream();
        f.Write(A("%PDF-1.4\n"));
        var offs = new long[total + 1];
        for (int k = 1; k <= total; k++)
        {
            offs[k] = f.Position;
            f.Write(A($"{k} 0 obj\n"));
            f.Write(objs[k]);
            f.Write(A("\nendobj\n"));
        }
        long xref = f.Position;
        f.Write(A($"xref\n0 {total + 1}\n0000000000 65535 f \n"));
        for (int k = 1; k <= total; k++) f.Write(A($"{offs[k]:D10} 00000 n \n"));
        f.Write(A($"trailer\n<< /Size {total + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
        File.WriteAllBytes(path, f.ToArray());
    }
}
