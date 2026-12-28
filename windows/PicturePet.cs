using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

/// Builds an editable, procedural character from the dominant colours and texture of a picture.
static class PicturePet
{
    const int Side = 96;

    sealed class Sample
    {
        public double r, g, b, weight;
    }

    sealed class Cluster
    {
        public double r, g, b, weight;
    }

    sealed class Info
    {
        public List<Sample> samples;
        public List<Cluster> clusters;
        public double edge, across, down, coverage;
        public bool transparent;
    }

    public static string NameFor(string file)
    {
        string name = Path.GetFileNameWithoutExtension(file) ?? "";
        name = string.Join(" ", name.Replace('_', ' ').Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
        if (name.Length == 0 || name.All(c => char.IsDigit(c) || char.IsPunctuation(c) || char.IsWhiteSpace(c))) return Lang.L("picture.makePetDefault");
        var e = StringInfo.GetTextElementEnumerator(name); var b = new StringBuilder();
        for (int i = 0; e.MoveNext() && i < 24; i++) b.Append(e.GetTextElement());
        return b.ToString().Trim();
    }

    public static Style Make(string file, string name)
    {
        using (var source = Image.FromFile(file))
        {
            double aspect = (double)source.Width / Math.Max(1, source.Height);
            using (var small = Square(source))
            {
                var info = Read(small);
                return Build(info, aspect, string.IsNullOrWhiteSpace(name) ? Lang.L("picture.makePetDefault") : name);
            }
        }
    }

    static Bitmap Square(Image source)
    {
        int side = Math.Max(1, Math.Min(source.Width, source.Height));
        var crop = new Rectangle((source.Width - side) / 2, (source.Height - side) / 2, side, side);
        var small = new Bitmap(Side, Side, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.Clear(Color.Transparent); g.CompositingMode = CompositingMode.SourceCopy; g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality; using (var attributes = new ImageAttributes())
                { attributes.SetWrapMode(WrapMode.TileFlipXY); g.DrawImage(source, new Rectangle(0, 0, Side, Side), crop.X, crop.Y, crop.Width, crop.Height, GraphicsUnit.Pixel, attributes); }
        }
        return small;
    }

    static Info Read(Bitmap image)
    {
        var pixels = new Color[Side * Side];
        for (int y = 0; y < Side; y++) for (int x = 0; x < Side; x++) pixels[y * Side + x] = image.GetPixel(x, y);

        int border = 0, opaque = 0; double br = 0, bg = 0, bb = 0;
        for (int y = 0; y < Side; y++) for (int x = 0; x < Side; x++)
        {
            var c = pixels[y * Side + x]; if (c.A < 64) continue; opaque++;
            if (x >= 5 && x < Side - 5 && y >= 5 && y < Side - 5) continue;
            border++; br += c.R; bg += c.G; bb += c.B;
        }
        if (opaque < 24) throw new ArgumentException("The picture has no visible pixels.");
        double mr = br / Math.Max(1, border), mg = bg / Math.Max(1, border), mb = bb / Math.Max(1, border), variance = 0;
        for (int y = 0; y < Side; y++) for (int x = 0; x < Side; x++)
        {
            if (x >= 5 && x < Side - 5 && y >= 5 && y < Side - 5) continue;
            var c = pixels[y * Side + x]; if (c.A < 64) continue;
            double dr = c.R - mr, dg = c.G - mg, db = c.B - mb; variance += dr * dr + dg * dg + db * db;
        }
        double deviation = Math.Sqrt(variance / Math.Max(1, border * 3));
        bool flatBorder = border > 0 && border * 100 >= opaque * 15 && deviation < 32 && (mr + mg + mb) / 3 > 18;
        bool transparent = pixels.Count(c => c.A < 128) > pixels.Length / 12;

        List<Sample> samples = null; bool[] valid = null;
        if (flatBorder)
        {
            Collect(pixels, true, mr, mg, mb, out samples, out valid);
            if (samples.Count < 24) samples = null;
        }
        if (samples == null) Collect(pixels, false, mr, mg, mb, out samples, out valid);
        if (samples.Count < 12) throw new ArgumentException("The picture has too little visible colour.");

        double gx = 0, gy = 0; int nx = 0, ny = 0;
        for (int y = 0; y < Side; y++) for (int x = 0; x < Side; x++)
        {
            int i = y * Side + x; if (!valid[i]) continue;
            if (x + 1 < Side && valid[i + 1]) { gx += Math.Abs(Lum(pixels[i + 1]) - Lum(pixels[i])); nx++; }
            if (y + 1 < Side && valid[i + Side]) { gy += Math.Abs(Lum(pixels[i + Side]) - Lum(pixels[i])); ny++; }
        }
        return new Info {
            samples = samples, clusters = Clusters(samples), transparent = transparent, coverage = (double)samples.Count / opaque,
            across = gx / Math.Max(1, nx), down = gy / Math.Max(1, ny), edge = (gx / Math.Max(1, nx) + gy / Math.Max(1, ny)) * 0.5
        };
    }

    static void Collect(Color[] pixels, bool cut, double mr, double mg, double mb, out List<Sample> samples, out bool[] valid)
    {
        samples = new List<Sample>(); valid = new bool[pixels.Length];
        for (int y = 0; y < Side; y++) for (int x = 0; x < Side; x++)
        {
            int i = y * Side + x; var c = pixels[i]; if (c.A < 64) continue;
            if (cut) { double dr = c.R - mr, dg = c.G - mg, db = c.B - mb; if (Math.Sqrt(dr * dr + dg * dg + db * db) < 48) continue; }
            double dx = (x - (Side - 1) * 0.5) / (Side * 0.5), dy = (y - (Side - 1) * 0.5) / (Side * 0.5);
            double weight = (0.35 + 1.65 * Math.Exp(-(dx * dx + dy * dy) * 1.8)) * c.A / 255.0;
            samples.Add(new Sample { r = c.R, g = c.G, b = c.B, weight = weight }); valid[i] = true;
        }
    }

    static List<Cluster> Clusters(List<Sample> samples)
    {
        var centers = new List<double[]>();
        bool Add(double r, double g, double b)
        {
            if (!centers.All(c => Distance(c[0], c[1], c[2], r, g, b) > 30)) return false;
            centers.Add(new[] { r, g, b }); return true;
        }
        double total = samples.Sum(s => s.weight);
        Add(samples.Sum(s => s.r * s.weight) / total, samples.Sum(s => s.g * s.weight) / total, samples.Sum(s => s.b * s.weight) / total);

        var byLight = samples.OrderBy(Lum).ToList(); int dark = byLight.Count / 3;
        double[] Range(int a, int b)
        {
            double w = 0, r = 0, g = 0, bl = 0; for (int i = a; i < b; i++) { var s = byLight[i]; w += s.weight; r += s.r * s.weight; g += s.g * s.weight; bl += s.b * s.weight; }
            return w > 0 ? new[] { r / w, g / w, bl / w } : new[] { 0.0, 0.0, 0.0 };
        }
        var lo = Range(0, Math.Max(1, dark)); Add(lo[0], lo[1], lo[2]);
        var hi = Range(dark, byLight.Count); Add(hi[0], hi[1], hi[2]);
        var vivid = samples.OrderByDescending(s => (Math.Max(s.r, Math.Max(s.g, s.b)) - Math.Min(s.r, Math.Min(s.g, s.b))) * s.weight).First();
        Add(vivid.r, vivid.g, vivid.b);
        while (centers.Count < 4)
        {
            Sample far = null; double best = -1;
            foreach (var s in samples)
            {
                double d = centers.Min(c => Distance(c[0], c[1], c[2], s.r, s.g, s.b)); double score = d * d * s.weight;
                if (score > best) { best = score; far = s; }
            }
            if (far == null || best <= 0 || !Add(far.r, far.g, far.b)) break;
        }

        var assign = new int[samples.Count]; double[] wr = new double[centers.Count], wg = new double[centers.Count], wb = new double[centers.Count], ww = new double[centers.Count];
        for (int step = 0; step < 14; step++)
        {
            Array.Clear(wr, 0, wr.Length); Array.Clear(wg, 0, wg.Length); Array.Clear(wb, 0, wb.Length); Array.Clear(ww, 0, ww.Length);
            for (int i = 0; i < samples.Count; i++)
            {
                var s = samples[i]; int at = 0; double best = double.MaxValue;
                for (int c = 0; c < centers.Count; c++) { double d = Distance(centers[c][0], centers[c][1], centers[c][2], s.r, s.g, s.b); if (d < best) { best = d; at = c; } }
                assign[i] = at; wr[at] += s.r * s.weight; wg[at] += s.g * s.weight; wb[at] += s.b * s.weight; ww[at] += s.weight;
            }
            for (int c = 0; c < centers.Count; c++) if (ww[c] > 0) { centers[c][0] = wr[c] / ww[c]; centers[c][1] = wg[c] / ww[c]; centers[c][2] = wb[c] / ww[c]; }
        }
        var actual = new double[centers.Count];
        for (int i = 0; i < samples.Count; i++) actual[assign[i]] += samples[i].weight;
        return Enumerable.Range(0, centers.Count).Where(i => actual[i] / total >= 0.012).Select(i => new Cluster { r = centers[i][0], g = centers[i][1], b = centers[i][2], weight = actual[i] / total }).OrderByDescending(c => c.weight).ToList();
    }

    static Style Build(Info info, double aspect, string name)
    {
        var all = info.clusters;
        var main = all[0];
        Cluster second = null; double pick = -1;
        foreach (var c in all.Skip(1))
        {
            double d = Distance(main.r, main.g, main.b, c.r, c.g, c.b), score = c.weight * (0.35 + Math.Min(1, d / 150));
            if (d >= 32 && score > pick) { pick = score; second = c; }
        }
        double observed = second == null ? 0 : Distance(main.r, main.g, main.b, second.r, second.g, second.b);
        string fur = Hex(main.r, main.g, main.b);
        string fur2 = second != null && observed >= 42 ? Hex(second.r, second.g, second.b) : Shift(main.r, main.g, main.b, Lum(main.r, main.g, main.b) > 0.58 ? -0.42 : 0.52);
        if (HexDistance(fur, fur2) < 45) fur2 = Shift(main.r, main.g, main.b, Lum(main.r, main.g, main.b) > 0.45 ? -0.48 : 0.58);

        double ml = Lum(main.r, main.g, main.b), sl = second == null ? Lum(main.r, main.g, main.b) : Lum(second.r, second.g, second.b);
        double ms = Sat(main.r, main.g, main.b), mh = Hue(main.r, main.g, main.b);
        Pattern pattern = Pattern.solid;
        if (second != null && observed >= 42)
        {
            double extra = all.Skip(1).Sum(c => c.weight);
            if (ml > 0.78 && sl < 0.38) pattern = Pattern.tuxedo;
            else if (info.across > info.down * 1.35 && info.across > 0.015) pattern = Pattern.tabby;
            else if (all.Count >= 3 && extra > 0.2 && observed > 62) pattern = Pattern.patches;
            else if (info.edge > 0.095) pattern = info.across > info.down * 1.12 ? Pattern.tabby : Pattern.spots;
            else if (Math.Abs(ml - sl) > 0.34) pattern = ml > 0.62 && sl < 0.52 ? Pattern.points : Pattern.patches;
            else pattern = observed > 65 ? Pattern.patches : Pattern.tabby;
        }

        Cluster vivid = all.Skip(1).Where(c => Distance(main.r, main.g, main.b, c.r, c.g, c.b) > 60 && (second == null || Distance(second.r, second.g, second.b, c.r, c.g, c.b) > 45) && HueGap(Hue(main.r, main.g, main.b), Hue(c.r, c.g, c.b)) > 0.12)
            .OrderByDescending(c => (Math.Max(c.r, Math.Max(c.g, c.b)) - Math.Min(c.r, Math.Min(c.g, c.b))) * (0.3 + c.weight) * (Lum(c.r, c.g, c.b) > 0.25 ? 1 : 0)).FirstOrDefault();
        bool hasVivid = vivid != null && Sat(vivid.r, vivid.g, vivid.b) > 0.42 && Lum(vivid.r, vivid.g, vivid.b) > 0.25 && Distance(main.r, main.g, main.b, vivid.r, vivid.g, vivid.b) > 55;
        double eyeHue = ms > 0.12 ? (mh + 0.5) % 1 : (ml > 0.55 ? 0.58 : 0.13);
        string eye = hasVivid ? Hex(vivid.r, vivid.g, vivid.b) : Hsv(eyeHue, Clamp(0.62 + ms * 0.18, 0.62, 0.82), 0.88);
        string accent = hasVivid ? eye : Hsv((eyeHue + 0.08) % 1, 0.72, 0.9);
        double outlineLum = ml * 0.42 + sl * 0.58;
        string outline = outlineLum > 0.62 ? Shift(main.r, main.g, main.b, -0.58) : "FAFAF7";
        Animal animal = Animal.cat;
        if (info.transparent && aspect < 0.7 && ml > 0.5) animal = Animal.bunny;
        else if (!info.transparent && info.coverage > 0.68 && aspect > 0.78 && aspect < 1.28 && ml < 0.46 && mh > 0.02 && mh < 0.16 && ms > 0.12) animal = Animal.bear;

        var s = new Style {
            name = name, animal = animal, pattern = pattern, fur = fur, fur2 = fur2, eye = eye, pupil = "171416", pupilSize = 0.72f, eyeSize = 0.96f,
            outline = outline, outlineWidth = 1, inner = Hsv(0.97, 0.26, 0.9), nose = true, accent = accent, accessoryColor = hasVivid ? accent : fur2,
            chub = (float)Clamp(0.92 + info.coverage * 0.2, 0.92, 1.16), head = 1, ears = (float)Clamp(0.86 + info.edge * 1.8, 0.86, 1.24),
            tail = (float)Clamp(0.8 + info.down * 2, 0.8, 1.18), fluff = animal == Animal.bunny || animal == Animal.bear ? 1 : (float)Clamp(1.05 + info.edge * 2.4, 1.05, 2.2),
            word = Style.Word(animal)
        };
        if (animal == Animal.bunny) { s.pattern = Pattern.solid; s.inner = Hsv(0.96, 0.35, 0.94); s.fluff = 1; }
        if (animal == Animal.bear) { s.chub = Math.Max(1.12f, s.chub); }
        return s;
    }

    static double Lum(Sample s) => (0.2126 * s.r + 0.7152 * s.g + 0.0722 * s.b) / 255;
    static double Lum(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
    static double Lum(double r, double g, double b) => (0.2126 * r + 0.7152 * g + 0.0722 * b) / 255;
    static double Sat(double r, double g, double b) { double hi = Math.Max(r, Math.Max(g, b)), lo = Math.Min(r, Math.Min(g, b)); return hi <= 0 ? 0 : (hi - lo) / hi; }
    static double Hue(double r, double g, double b)
    {
        double rr = r / 255, gg = g / 255, bb = b / 255, hi = Math.Max(rr, Math.Max(gg, bb)), lo = Math.Min(rr, Math.Min(gg, bb)), d = hi - lo;
        if (d < 1e-6) return 0;
        double h = hi == rr ? ((gg - bb) / d + (gg < bb ? 6 : 0)) : hi == gg ? (bb - rr) / d + 2 : (rr - gg) / d + 4;
        return h / 6;
    }
    static double HueGap(double a, double b) { double d = Math.Abs(a - b); return Math.Min(d, 1 - d); }
    static double Distance(double r1, double g1, double b1, double r2, double g2, double b2) => Math.Sqrt((r1 - r2) * (r1 - r2) + (g1 - g2) * (g1 - g2) + (b1 - b2) * (b1 - b2));
    static double HexDistance(string a, string b) { var x = Style.Rgb(a); var y = Style.Rgb(b); return Distance(x.R, x.G, x.B, y.R, y.G, y.B); }
    static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(hi, v));
    static string Hex(double r, double g, double b) => Style.Hex((int)Math.Round(Clamp(r, 0, 255)), (int)Math.Round(Clamp(g, 0, 255)), (int)Math.Round(Clamp(b, 0, 255)));
    static string Shift(double r, double g, double b, double amount)
    {
        double target = amount >= 0 ? 255 : 0, k = Math.Abs(amount); return Hex(r + (target - r) * k, g + (target - g) * k, b + (target - b) * k);
    }
    static string Hsv(double h, double s, double v)
    {
        h = (h - Math.Floor(h)) * 6; double F(double n) { double k = (n + h) % 6; return v - v * s * Math.Max(0, Math.Min(Math.Min(k, 4 - k), 1)); }
        return Hex(F(5) * 255, F(3) * 255, F(1) * 255);
    }
}
