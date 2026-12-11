using System.Text.Json;
using TaskbarLyrics.Core.Models;
using TaskbarLyrics.Core.Utilities;
using static TaskbarLyrics.Core.Services.ResolvedLyricCacheRecords;

namespace TaskbarLyrics.Core.Services;

internal sealed class LegacyLyricCacheImport(string directory)
{
    internal void Import(LyricCacheKind kind, Action<string, object> import)
    {
        switch (kind)
        {
            case LyricCacheKind.Raw:
                ReadDictionary<RawLyricCacheEnvelope>(LyricPipelineCache.RawFileName, import);
                break;
            case LyricCacheKind.Resolved:
                ReadResolved(import);
                break;
        }
    }

    private FileStream? Open(string name)
    {
        try
        {
            return new FileStream(Path.Combine(directory, name), FileMode.Open, FileAccess.Read,
                FileShare.Read, 4096, FileOptions.SequentialScan);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    private void ReadDictionary<T>(string name, Action<string, T> import) where T : class
    {
        using var stream = Open(name);
        if (stream is null)
        {
            return;
        }

        var reader = new JsonRecordReader(stream);
        reader.Expect(JsonTokenType.StartObject);
        while (reader.ReadProperty() is { } key)
        {
            if (reader.ReadValue<T>() is { } value)
            {
                import(key, value);
            }
        }

        reader.Expect(JsonTokenType.None);
    }

    private void ReadResolved(Action<string, ResolvedLyricCacheEntry> import)
    {
        using var stream = Open(JsonResolvedLyricCache.DefaultFileName);
        if (stream is null)
        {
            ReadLegacyBindings(import);
            return;
        }

        var reader = new JsonRecordReader(stream);
        reader.Expect(JsonTokenType.StartObject);
        var version = 0;
        var foundEntries = false;
        while (reader.ReadProperty() is { } property)
        {
            if (property.Equals("version", StringComparison.OrdinalIgnoreCase))
            {
                version = reader.ReadValue<int>();
            }
            else if (property.Equals("entries", StringComparison.OrdinalIgnoreCase) && !foundEntries)
            {
                foundEntries = true;
                reader.Expect(JsonTokenType.StartObject);
                while (reader.ReadProperty() is { } key)
                {
                    var entry = reader.ReadValue<ResolvedLyricCacheEntry>(SerializerOptions);
                    if (entry is not null && IsValidEntry(key, entry))
                    {
                        import(key, entry);
                    }
                }
            }
            else
            {
                reader.ReadValue<JsonElement>();
            }
        }

        reader.Expect(JsonTokenType.None);
        if (!foundEntries || (version != 1 && version != JsonResolvedLyricCache.CurrentVersion))
        {
            throw new JsonException("Unsupported final lyric cache version or missing entries.");
        }
    }

    private void ReadLegacyBindings(Action<string, ResolvedLyricCacheEntry> import)
    {
        using var stream = Open(JsonResolvedLyricCache.LegacyFileName);
        if (stream is null)
        {
            return;
        }

        var reader = new JsonRecordReader(stream);
        reader.Expect(JsonTokenType.StartObject);
        var version = 0;
        var foundBindings = false;
        while (reader.ReadProperty() is { } property)
        {
            if (property.Equals("version", StringComparison.OrdinalIgnoreCase))
            {
                version = reader.ReadValue<int>();
            }
            else if (property.Equals("bindings", StringComparison.OrdinalIgnoreCase) && !foundBindings)
            {
                foundBindings = true;
                reader.Expect(JsonTokenType.StartArray);
                while (reader.TryReadValue<LegacyBindingRecord>(SerializerOptions, out var binding))
                {
                    if (!TryConvertLegacyBinding(binding, out var key, out var entry))
                    {
                        throw new JsonException("A legacy lyric binding is invalid.");
                    }

                    import(key, entry!);
                }
            }
            else
            {
                reader.ReadValue<JsonElement>();
            }
        }

        reader.Expect(JsonTokenType.None);
        if (!foundBindings || version != 1)
        {
            throw new JsonException("Unsupported legacy lyric binding version or missing records.");
        }
    }

    internal void DeleteSources()
    {
        foreach (var name in new[] { LyricPipelineCache.RawFileName, LyricPipelineCache.ParsedFileName,
                     JsonResolvedLyricCache.DefaultFileName, JsonResolvedLyricCache.LegacyFileName })
        {
            try
            {
                File.Delete(Path.Combine(directory, name));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.Warn($"Failed to clear old lyric cache '{name}': {exception.Message}");
            }
        }
    }

    // The legacy dictionaries are JSON objects. Retain at most a buffer for the current record when walking them.
    private sealed class JsonRecordReader
    {
        private readonly Stream _stream;
        private byte[] _buffer = new byte[32 * 1024];
        private int _offset;
        private int _length;
        private bool _endOfStream;
        private JsonReaderState _state;

        internal JsonRecordReader(Stream stream)
        {
            _stream = stream;
            _length = stream.ReadAtLeast(_buffer, 3, false);
            if (_buffer.AsSpan(0, _length).StartsWith("\uFEFF"u8))
            {
                _offset = 3;
            }
        }

        internal void Expect(JsonTokenType expected)
        {
            if (ReadToken(out _) != expected)
            {
                throw new JsonException($"Expected {expected}.");
            }
        }

        internal string? ReadProperty()
        {
            return ReadToken(out var property) switch
            {
                JsonTokenType.EndObject => null,
                JsonTokenType.PropertyName => property,
                _ => throw new JsonException("Expected a cache record name.")
            };
        }

        private JsonTokenType ReadToken(out string? property)
        {
            while (true)
            {
                var reader = NewReader();
                if (reader.Read())
                {
                    property = reader.TokenType == JsonTokenType.PropertyName ? reader.GetString() : null;
                    Consume(reader);
                    return reader.TokenType;
                }

                Consume(reader);
                if (_endOfStream)
                {
                    property = null;
                    return JsonTokenType.None;
                }

                Fill();
            }
        }

        internal T? ReadValue<T>(JsonSerializerOptions? options = null) =>
            TryReadValue<T>(options, out var result) ? result : throw new JsonException("Expected a cache record.");

        internal bool TryReadValue<T>(JsonSerializerOptions? options, out T? result)
        {
            while (true)
            {
                var reader = NewReader();
                if (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndArray)
                    {
                        Consume(reader);
                        result = default;
                        return false;
                    }

                    var start = (int)reader.TokenStartIndex;
                    if (reader.TrySkip())
                    {
                        result = JsonSerializer.Deserialize<T>(
                            _buffer.AsSpan(_offset + start, (int)reader.BytesConsumed - start), options);
                        Consume(reader);
                        return true;
                    }
                }

                if (_endOfStream)
                {
                    throw new JsonException("Incomplete cache record.");
                }

                Fill();
            }
        }

        private Utf8JsonReader NewReader() => new(_buffer.AsSpan(_offset, _length - _offset), _endOfStream, _state);

        private void Consume(Utf8JsonReader reader)
        {
            _offset += (int)reader.BytesConsumed;
            _state = reader.CurrentState;
        }

        private void Fill()
        {
            var remaining = _length - _offset;
            _buffer.AsSpan(_offset, remaining).CopyTo(_buffer);
            _offset = 0;
            if (remaining == _buffer.Length)
            {
                Array.Resize(ref _buffer, checked(_buffer.Length * 2));
            }

            var count = _stream.Read(_buffer.AsSpan(remaining));
            _length = remaining + count;
            _endOfStream = count == 0;
        }
    }
}
