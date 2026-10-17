using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Reactor.Utilities.Extensions;
using UnityEngine;
using UnityEngine.AddressableAssets;

namespace TheOtherRoles.Modules.CustomHats;

public static class CustomHatManager
{
    public const string ResourcesDirectory = "TheOtherHats";
    public const string InnerslothPackageName = "Innersloth Hats";
    public const string DeveloperPackageName = "Developer Hats";

    internal static readonly Tuple<string, string> Repository = new("TheOtherRolesAU", "TheOtherHats");

    internal static readonly string ManifestFileName = "CustomHats.json";

    internal static List<CustomHat> UnregisteredHats = new();
    internal static readonly Dictionary<string, HatViewData> ViewDataCache = new();
    internal static readonly Dictionary<string, HatExtension> ExtensionCache = new();

    internal static readonly HatsLoader Loader;

    static CustomHatManager()
    {
        Loader = TheOtherRolesPlugin.Instance.AddComponent<HatsLoader>();
    }

    internal static string RepositoryUrl
    {
        get
        {
            var (owner, repository) = Repository;
            return (Helpers.isChinese() ? "https://v6.gh-proxy.org/" : "") +
                   $"https://raw.githubusercontent.com/{owner}/{repository}/master";
        }
    }

#if ANDROID
    internal static string CustomSkinsDirectory =>
        Path.Combine(Environment.GetEnvironmentVariable("STAR_DATA_PATH")!, ResourcesDirectory);
#else
    internal static string CustomSkinsDirectory =>
        Path.Combine(Path.GetDirectoryName(Application.dataPath)!, ResourcesDirectory);
#endif

    internal static string HatsDirectory => CustomSkinsDirectory;

    internal static HatExtension TestExtension { get; private set; }

    internal static void LoadHats()
    {
        if (HatsLoader.ManifestFetched || HatsLoader.DownloadComplete) return;
        Loader.FetchHats();
    }

    internal static bool TryGetCached(this HatParent hatParent, out HatViewData asset)
    {
        if (hatParent && hatParent.Hat) return hatParent.Hat.TryGetCached(out asset);
        asset = null;
        return false;
    }

    internal static bool TryGetCached(this HatData hat, out HatViewData asset)
    {
        return ViewDataCache.TryGetValue(hat.name, out asset);
    }

    internal static bool IsCached(this HatData hat)
    {
        return ViewDataCache.ContainsKey(hat.name);
    }

    internal static bool IsCached(this HatParent hatParent)
    {
        return hatParent.Hat.IsCached();
    }

    internal static HatData CreateHatBehaviour(CustomHat ch, bool testOnly = false)
    {
        var viewData = ViewDataCache[ch.Name] = ScriptableObject.CreateInstance<HatViewData>();
        var hat = ScriptableObject.CreateInstance<HatData>();

        viewData.MainImage = CreateHatSprite(ch.Resource);
        if (viewData.MainImage == null) throw new FileNotFoundException("File not downloaded yet");
        viewData.FloorImage = viewData.MainImage;
        if (ch.BackResource != null)
        {
            viewData.BackImage = CreateHatSprite(ch.BackResource);
            ch.Behind = true;
        }

        if (ch.ClimbResource != null)
        {
            viewData.ClimbImage = CreateHatSprite(ch.ClimbResource);
            viewData.LeftClimbImage = viewData.ClimbImage;
        }

        hat.name = ch.Name;
        hat.displayOrder = 99;
        hat.ProductId = "hat_" + ch.Name.Replace(' ', '_');
        hat.InFront = !ch.Behind;
        hat.NoBounce = !ch.Bounce;
        hat.ChipOffset = new Vector2(0f, 0.2f);
        hat.Free = true;

        var extend = new HatExtension
        {
            Author = ch.Author ?? "Unknown",
            Package = ch.Package ?? "Misc.",
            Condition = ch.Condition ?? "none",
            Adaptive = ch.Adaptive
        };

        if (ch.FlipResource != null) extend.FlipImage = CreateHatSprite(ch.FlipResource);

        if (ch.BackFlipResource != null) extend.BackFlipImage = CreateHatSprite(ch.BackFlipResource);

        if (testOnly)
        {
            TestExtension = extend;
            TestExtension.Condition = hat.name;
        }
        else
        {
            ExtensionCache[hat.name] = extend;
        }

        hat.ViewDataRef = new AssetReference(ViewDataCache[hat.name].Pointer);
        hat.CreateAddressableAsset();
        return hat;
    }

    private static Sprite CreateHatSprite(string path)
    {
        var texture = loadTextureFromDisk(Path.Combine(HatsDirectory, path));
        if (texture == null)
        {
            var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(path);
            if (stream == null) return null;
            var data = stream.ReadFully();
            texture = new Texture2D(0, 0, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            texture.LoadImage(data, false);
        }

        if (texture == null) return null;
        var sprite = Sprite.Create(texture,
            new Rect(0, 0, texture.width, texture.height),
            new Vector2(0.53f, 0.575f),
            texture.width * 0.375f);
        if (sprite == null) return null;
        texture.hideFlags |= HideFlags.HideAndDontSave | HideFlags.DontUnloadUnusedAsset;
        sprite.hideFlags |= HideFlags.HideAndDontSave | HideFlags.DontUnloadUnusedAsset;

        return sprite;
    }

    // Check for the first 8 bytes all valid PNGs should have so we can (hopefully lol) detect corrupted images
    private static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    private static bool isValidPng(byte[] data)
    {
        if (data == null || data.Length < PngSignature.Length) return false;
        for (var i = 0; i < PngSignature.Length; i++)
            if (data[i] != PngSignature[i]) return false;
        return true;
    }

    private static Texture2D loadTextureFromDisk(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var byteTexture = File.ReadAllBytes(path);
                if (!isValidPng(byteTexture))
                {
                    TheOtherRolesPlugin.Logger.LogWarning("dont load corrupt/invalid file " + path);
                    return null;
                }

                var texture = new Texture2D(2, 2, TextureFormat.ARGB32, true);
                texture.LoadImage(byteTexture, false);
                return texture;
            }
        }
        catch
        {
            TheOtherRolesPlugin.Logger.LogError("Error loading texture from disk: " + path);
        }

        return null;
    }

    public static List<CustomHat> CreateHatDetailsFromFileNames(string[] fileNames, bool fromDisk = false)
    {
        var fronts = new Dictionary<string, CustomHat>();
        var backs = new Dictionary<string, string>();
        var flips = new Dictionary<string, string>();
        var backFlips = new Dictionary<string, string>();
        var climbs = new Dictionary<string, string>();

        foreach (var fileName in fileNames)
        {
            var index = fileName.LastIndexOf("\\", StringComparison.InvariantCulture) + 1;
            var s = fromDisk ? fileName[index..].Split('.')[0] : fileName.Split('.')[3];
            var p = s.Split('_');
            var options = new HashSet<string>(p);
            if (options.Contains("back") && options.Contains("flip"))
                backFlips[p[0]] = fileName;
            else if (options.Contains("climb"))
                climbs[p[0]] = fileName;
            else if (options.Contains("back"))
                backs[p[0]] = fileName;
            else if (options.Contains("flip"))
                flips[p[0]] = fileName;
            else
                fronts[p[0]] = new CustomHat
                {
                    Resource = fileName,
                    Name = p[0].Replace('-', ' '),
                    Bounce = options.Contains("bounce"),
                    Adaptive = options.Contains("adaptive"),
                    Behind = options.Contains("behind")
                };
        }

        var hats = new List<CustomHat>();

        foreach (var frontKvP in fronts)
        {
            var k = frontKvP.Key;
            var hat = frontKvP.Value;
            backs.TryGetValue(k, out var backResource);
            climbs.TryGetValue(k, out var climbResource);
            flips.TryGetValue(k, out var flipResource);
            backFlips.TryGetValue(k, out var backFlipResource);
            if (backResource != null) hat.BackResource = backResource;
            if (climbResource != null) hat.ClimbResource = climbResource;
            if (flipResource != null) hat.FlipResource = flipResource;
            if (backFlipResource != null) hat.BackFlipResource = backFlipResource;
            if (hat.BackResource != null) hat.Behind = true;
            hats.Add(hat);
        }

        return hats;
    }

    internal static List<CustomHat> SanitizeHats(SkinsConfigFile response)
    {
        foreach (var hat in response.Hats)
        {
            hat.Resource = SanitizeFileName(hat.Resource);
            hat.BackResource = SanitizeFileName(hat.BackResource);
            hat.ClimbResource = SanitizeFileName(hat.ClimbResource);
            hat.FlipResource = SanitizeFileName(hat.FlipResource);
            hat.BackFlipResource = SanitizeFileName(hat.BackFlipResource);
        }

        return response.Hats;
    }

    private static string SanitizeFileName(string path)
    {
        if (path == null || !path.EndsWith(".png")) return null;
        return path.Replace("\\", "")
            .Replace("/", "")
            .Replace("*", "")
            .Replace("..", "");
    }

    private static bool ResourceRequireDownload(string resFile, string resHash, HashAlgorithm algorithm)
    {
        var filePath = Path.Combine(HatsDirectory, resFile);
        if (resHash == null || !File.Exists(filePath)) return true;
        using var stream = File.OpenRead(filePath);
        var hash = BitConverter.ToString(algorithm.ComputeHash(stream))
            .Replace("-", string.Empty)
            .ToLowerInvariant();
        return !resHash.Equals(hash);
    }

    internal static List<string> GenerateDownloadList(List<CustomHat> hats)
    {
        var algorithm = MD5.Create();
        var toDownload = new List<string>();

        foreach (var hat in hats)
        {
            var files = new List<Tuple<string, string>>
            {
                new(hat.Resource, hat.ResHashA),
                new(hat.BackResource, hat.ResHashB),
                new(hat.ClimbResource, hat.ResHashC),
                new(hat.FlipResource, hat.ResHashF),
                new(hat.BackFlipResource, hat.ResHashBf)
            };
            foreach (var (fileName, fileHash) in files)
                if (fileName != null && ResourceRequireDownload(fileName, fileHash, algorithm))
                    toDownload.Add(fileName);
        }

        return toDownload;
    }
}
