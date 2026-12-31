using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using iNKORE.UI.WPF.Modern;
using iNKORE.UI.WPF.Modern.Controls;

namespace FishAudioReadme;

internal static class Program
{
    private static readonly string[] Locales = ["zh-CN", "zh-TW", "en", "ja", "ko", "ru", "tr"];
    private static readonly string[] Scenes =
    [
        "discover", "discover-narrow", "discover-dark", "discover-narrow-dark",
        "voices", "voices-dark", "by-name", "by-name-dark", "by-id", "by-id-dark",
        "sample", "sample-dark", "actions", "actions-dark", "language-presets", "language-presets-dark",
        "pace", "pace-dark", "generation", "generation-dark"
    ];

    [STAThread]
    private static int Main(string[] args)
    {
        if (args is not (["--render"] or ["--render", "--stage"]) || !File.Exists("tools/FishAudioReadme/FishAudioReadme.csproj"))
        {
            Console.Error.WriteLine("Run mise run tools:readme [-- --stage] from the repository root.");
            return 2;
        }

        var output = args.Length == 2 ? ".scratch/readme" : "docs/assets";
        var pending = new Dictionary<string, byte[]>();
        var stage = "initialize";
        try
        {
            var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            application.Resources.MergedDictionaries.Add(new ThemeResources { RequestedTheme = ApplicationTheme.Light });
            application.Resources.MergedDictionaries.Add(new XamlControlsResources());
            foreach (var locale in Locales)
            {
                Console.WriteLine($"Rendering {locale}");
                stage = $"{locale} settings";
                CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(locale);
                var images = Screenshots.Render(locale);
                foreach (var name in Scenes)
                {
                    stage = $"{locale}/{name}";
                    pending.Add($"{stage}.png", Encode(name, images[name]));
                }
            }

            // Finish every render and decode before replacing any tracked file.
            foreach (var (relative, bytes) in pending)
            {
                stage = $"write {relative}";
                Publish(output, relative, bytes);
            }
            Console.WriteLine($"Rendered and checked {pending.Count} PNGs in {output}.");
            return 0;
        }
        catch (Exception error)
        {
            var location = new System.Diagnostics.StackTrace(error).GetFrames()
                .Select(frame => frame.GetMethod()).FirstOrDefault(method => method?.DeclaringType?.Namespace == nameof(FishAudioReadme));
            Console.Error.WriteLine($"README capture failed during {stage} in {location?.Name} ({error.GetType().Name}).");
            return 1;
        }
    }

    private static byte[] Encode(string name, BitmapSource bitmap)
    {
        if (name.EndsWith("-dark", StringComparison.Ordinal)) name = name[..^5];
        var dimensions = (bitmap.PixelWidth, bitmap.PixelHeight);
        var valid = name switch
        {
            "discover" => dimensions == (1800, 1300),
            "discover-narrow" => dimensions == (1356, 1372),
            "by-name" or "sample" or "actions" => dimensions == (636, 300),
            "voices" => dimensions is (1332, > 1600 and < 3000),
            "pace" => dimensions is (904 or 976, > 250 and < 800),
            "by-id" => dimensions is (1048 or 1172, > 350 and < 800),
            "generation" => dimensions is (1048 or 1172, > 700 and < 1700),
            "language-presets" => dimensions is (1332, >= 420 and < 1000),
            _ => false
        };
        if (!valid) throw new InvalidDataException();

        using var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
        stream.Position = 0;
        var decoded = new PngBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames.Single();
        if (dimensions != (decoded.PixelWidth, decoded.PixelHeight)) throw new InvalidDataException();

        // A valid PNG can still contain an empty crop. Check opaque ink across
        // the image, including the left-hand portrait in the enlarged preview.
        var region = name == "sample" ? new Int32Rect(50, 50, 200, 200)
            : new Int32Rect(12, 12, bitmap.PixelWidth - 24, bitmap.PixelHeight - 24);
        var pixels = new int[region.Width * region.Height];
        bitmap.CopyPixels(region, pixels, region.Width * 4, 0);
        if (pixels.Where(color => (color >>> 24) > 240).Distinct().Take(60).Count() < 60)
            throw new InvalidDataException();
        return stream.ToArray();
    }

    private static void Publish(string output, string relative, byte[] bytes)
    {
        var path = Environment.CurrentDirectory;
        foreach (var part in $"{output}/{relative}".Split('/'))
        {
            path = Path.Combine(path, part);
            if (new FileInfo(path).LinkTarget is not null || (File.Exists(path) || Directory.Exists(path))
                && File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException();
        }

        var existing = new FileInfo(path);
        if (existing.Exists && existing.Length == bytes.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
            return;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temporary); }
            catch { Console.Error.WriteLine("Could not clean up an incomplete README image."); }
            throw;
        }
    }
}
