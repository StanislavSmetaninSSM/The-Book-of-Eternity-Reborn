using System.Text;
using BookOfEternityClient.Core;
using Xunit;
namespace BookOfEternityClient.Tests;

public sealed class LocalSettingsImageTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "boe-config-image-" + Guid.NewGuid().ToString("N"));
    public LocalSettingsImageTests() => Directory.CreateDirectory(_root);

    [Theory]
    [InlineData("utf8", true)]
    [InlineData("utf8", false)]
    [InlineData("utf16le", true)]
    [InlineData("utf16be", true)]
    [InlineData("utf32le", true)]
    [InlineData("utf32be", true)]
    public void DerivedFileMatchesExactLegacyPreferenceSpliceAndKeepsOriginal(string format, bool bom)
    {
        var encoding = EncodingFor(format);
        var prefix = "{\"unknown\":\"Ключ\\u0020😀\",\"MortalIndependentReviewerEnabled\":";
        var suffix = ",\"language\":\"en\"}\r\n";
        // Place the decoded Boolean near a raw chunk boundary. Each encoding
        // preserves its own exact offset; no character-length byte shortcut.
        var width = encoding.GetByteCount(" ");
        var prefixBytes = encoding.GetByteCount(prefix) + (bom ? encoding.GetPreamble().Length : 0);
        var padding = new string(' ', (TrustedLocalFileImage.CopyBufferSize - 2 * width - prefixBytes) / width);
        var text = prefix + padding + "false" + suffix;
        var expected = Bytes(encoding, bom, prefix + padding + "true" + suffix);
        var original = Bytes(encoding, bom, text);
        var scope = new TrustedLocalFileScope([_root]);
        var path = Path.Combine(_root, "config.json");
        File.WriteAllBytes(path, original);
        var image = TrustedLocalFileImage.CaptureFile(scope, path);
        var target = Path.Combine(_root, "changed.json");
        var derived = StateManager.CreateReviewerPreferenceImage(image, scope, target, true);
        Assert.True(derived.IsFileBacked);
        Assert.Null(derived.Bytes);
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(expected, File.ReadAllBytes(target));
        Assert.Equal(StateManager.ReplaceArchivedReviewerPreference(original, true), expected);
        Assert.True(derived.MatchesFile(scope, target));
        Assert.True(StateManager.PrepareLocalLoadSettingsFromText(StateManager.ReadLocalSettingsImage(derived).Text)
            .MortalIndependentReviewerEnabled);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"language\":\"en\"}")]
    public void MissingPreferenceInsertionPreservesAllOtherBytes(string json)
    {
        var original = Bytes(Encoding.UTF8, true, json + "\r\n");
        var scope = new TrustedLocalFileScope([_root]);
        var source = Path.Combine(_root, "config.json");
        var target = Path.Combine(_root, "changed.json");
        File.WriteAllBytes(source, original);
        var result = StateManager.CreateReviewerPreferenceImage(TrustedLocalFileImage.CaptureFile(scope, source), scope, target, true);
        Assert.Equal(StateManager.ReplaceArchivedReviewerPreference(original, true), File.ReadAllBytes(target));
        Assert.True(StateManager.PrepareLocalLoadSettingsFromText(StateManager.ReadLocalSettingsImage(result).Text)
            .MortalIndependentReviewerEnabled);
        Assert.Equal(original, File.ReadAllBytes(source));
    }

    [Fact]
    public void ChangedSourceCannotBecomeDecodedOrDerivedConfiguration()
    {
        var scope = new TrustedLocalFileScope([_root]);
        var source = Path.Combine(_root, "config.json");
        var target = Path.Combine(_root, "changed.json");
        File.WriteAllText(source, "{\"language\":\"en\"}");
        var original = TrustedLocalFileImage.CaptureFile(scope, source);
        File.WriteAllText(source, "{\"language\":\"de\"}");
        Assert.Throws<InvalidDataException>(() => StateManager.ReadLocalSettingsImage(original));
        Assert.Throws<InvalidDataException>(() => StateManager.CreateReviewerPreferenceImage(original, scope, target, true));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void ReversibleEncodingRequiredForDerivedPreference()
    {
        var scope = new TrustedLocalFileScope([_root]);
        var source = Path.Combine(_root, "config.json");
        var target = Path.Combine(_root, "changed.json");
        // Legacy decoder substitutes an invalid UTF8 byte inside an unknown
        // string; derived edit must refuse lossy transformation.
        var prefix = Encoding.UTF8.GetBytes("{\"unknown\":\"");
        var suffix = Encoding.UTF8.GetBytes("\",\"mortalIndependentReviewerEnabled\":false}");
        File.WriteAllBytes(source, prefix.Concat(new byte[] { 0xff }).Concat(suffix).ToArray());
        var image = TrustedLocalFileImage.CaptureFile(scope, source);
        Assert.Throws<InvalidDataException>(() => StateManager.CreateReviewerPreferenceImage(image, scope, target, true));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public void FileBackedDecodeRetainsCaseInsensitiveNestedDuplicateRefusal()
    {
        var scope = new TrustedLocalFileScope([_root]);
        var source = Path.Combine(_root, "config.json");
        File.WriteAllBytes(source, Bytes(Encoding.Unicode, true, "{\"unknown\":{\"a\":1,\"A\":2}}"));
        var image = TrustedLocalFileImage.CaptureFile(scope, source);
        Assert.Throws<InvalidDataException>(() => StateManager.PrepareLocalLoadSettingsFromText(
            StateManager.ReadLocalSettingsImage(image).Text));
    }

    private static byte[] Bytes(Encoding encoding, bool bom, string text) =>
        (bom ? encoding.GetPreamble() : Array.Empty<byte>()).Concat(encoding.GetBytes(text)).ToArray();

    private static Encoding EncodingFor(string name) => name switch
    {
        "utf8" => new UTF8Encoding(true),
        "utf16le" => Encoding.Unicode,
        "utf16be" => Encoding.BigEndianUnicode,
        "utf32le" => new UTF32Encoding(false, true),
        "utf32be" => new UTF32Encoding(true, true),
        _ => throw new ArgumentOutOfRangeException(nameof(name))
    };

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
