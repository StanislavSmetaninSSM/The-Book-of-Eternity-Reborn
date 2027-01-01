using System.Text;
using System.Text.Json;
using BookOfEternityClient.Configuration;

namespace BookOfEternityClient.Core;

internal sealed record LocalSettingsSnapshot(byte[] Bytes, GameSettings Settings);

public partial class StateManager
{
    // The launcher and bridge admit case-insensitive configuration property
    // names. Decode that same local profile consistently, without changing
    // canonical gameplay JSON options or the camelCase writer.
    private static readonly JsonSerializerOptions SettingsReadJsonOpts =
        new(SharedJsonOptions.PrettyCamelCaseUnsafeRelaxed) { PropertyNameCaseInsensitive = true };

    internal async Task<LocalSettingsSnapshot> ReadLocalSettingsAsync(FileSystemManager.CanonicalWriteLease lease)
    {
        var bytes = await _fs.ReadLocalFileBytesAsync(lease, "config.json")
            ?? throw new InvalidDataException("config.json is absent; local bootstrap must complete before settings are read.");
        var loaded = DecodeLocalSettings(bytes);
        var candidate = CaptureRuntimeSnapshot().Settings;
        candidate.ApplyLoadedValues(loaded);
        return new(bytes, candidate);
    }

    internal byte[] EncodeLocalSettings(GameSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Encoding.UTF8.GetPreamble().Concat(JsonSerializer.SerializeToUtf8Bytes(settings, JsonOpts)).ToArray();
    }

    // Load authority is independent of a menu preview or the injected mutable receiver.
    internal static GameSettings PrepareLocalLoadSettings(byte[]? bytes)
    {
        var candidate = new GameSettings();
        if (bytes != null) candidate.ApplyLoadedValues(DecodeLocalSettings(bytes));
        return candidate;
    }

    // A player-local preference survives the archive's unrelated settings.
    // Preserve all other payload bytes, BOM, key spelling and line endings.
    internal static byte[] ReplaceArchivedReviewerPreference(byte[] archiveBytes,bool enabled)
    {
        using var stream=new MemoryStream(archiveBytes,writable:false);
        using var textReader=new StreamReader(stream,Encoding.UTF8,detectEncodingFromByteOrderMarks:true);
        var text=textReader.ReadToEnd();
        var encoding=textReader.CurrentEncoding;
        var preamble=encoding.GetPreamble();
        var hasPreamble=preamble.Length>0&&archiveBytes.AsSpan().StartsWith(preamble);
        var originalBody=encoding.GetBytes(text);
        if(!archiveBytes.AsSpan(hasPreamble?preamble.Length:0).SequenceEqual(originalBody))
            throw new InvalidDataException("Archived config encoding is not reversible.");
        var (startChar,endChar,value)=FindReviewerPreferencePatch(text,enabled);
        var updated=text[..startChar]+value+text[endChar..];
        return (hasPreamble?preamble:Array.Empty<byte>()).Concat(encoding.GetBytes(updated)).ToArray();
    }

    private static (int StartChar, int EndChar, string Value) FindReviewerPreferencePatch(string text,bool enabled)
    {
        var utf8=Encoding.UTF8.GetBytes(text);
        var reader=new Utf8JsonReader(utf8);
        var name=SettingsReadJsonOpts.PropertyNamingPolicy?.ConvertName(nameof(GameSettings.MortalIndependentReviewerEnabled))
            ??nameof(GameSettings.MortalIndependentReviewerEnabled);
        var comparison=SettingsReadJsonOpts.PropertyNameCaseInsensitive?StringComparison.OrdinalIgnoreCase:StringComparison.Ordinal;
        int start=-1,end=-1,closing=-1;
        var hasProperties=false;
        if(!reader.Read()||reader.TokenType!=JsonTokenType.StartObject)
            throw new InvalidDataException("Archived config must be a JSON object.");
        while(reader.Read())
        {
            if(reader.TokenType==JsonTokenType.PropertyName&&reader.CurrentDepth==1)
            {
                hasProperties=true;
                if(!string.Equals(reader.GetString(),name,comparison))continue;
                if(start>=0||!reader.Read()||reader.TokenType is not (JsonTokenType.True or JsonTokenType.False))
                    throw new InvalidDataException("Archived reviewer preference is not one Boolean.");
                start=checked((int)reader.TokenStartIndex);end=checked((int)reader.BytesConsumed);
            }
            else if(reader.TokenType==JsonTokenType.EndObject&&reader.CurrentDepth==0)
                closing=checked((int)reader.TokenStartIndex);
        }
        if(closing<0)throw new InvalidDataException("Archived config is incomplete.");
        var value=enabled?"true":"false";
        if(start<0)
        {
            start=end=closing;
            value=(hasProperties?",":"")+JsonSerializer.Serialize(name)+":"+value;
        }
        // Convert the JSON token byte offsets to source-encoding coordinates;
        // do not reserialize the object or lose unknown properties.
        var startChar=Encoding.UTF8.GetCharCount(utf8.AsSpan(0,start));
        var endChar=Encoding.UTF8.GetCharCount(utf8.AsSpan(0,end));
        return (startChar,endChar,value);
    }

    private static GameSettings DecodeLocalSettings(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return DecodeLocalSettingsText(reader.ReadToEnd());
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("config.json is invalid; its existing bytes have been preserved.", ex);
        }
    }

    internal static GameSettings PrepareLocalLoadSettingsFromText(string? text)
    {
        var candidate = new GameSettings();
        if (text != null) candidate.ApplyLoadedValues(DecodeLocalSettingsText(text));
        return candidate;
    }

    private static GameSettings DecodeLocalSettingsText(string text)
    {
        try
        {
            return StrictJsonAuthority.Deserialize<GameSettings>(text, SettingsReadJsonOpts, "config.json")
                ?? throw new InvalidDataException("config.json must contain a settings object.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("config.json is invalid; its existing bytes have been preserved.", ex);
        }
    }
}
