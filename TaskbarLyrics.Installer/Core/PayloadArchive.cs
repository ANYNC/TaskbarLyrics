using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace TaskbarLyrics.Installer.Core;

internal sealed record PayloadMetadata(
    uint FormatVersion,
    long PayloadOffset,
    long PayloadLength,
    long UncompressedBytes,
    byte[] PayloadSha256,
    string Version);

internal static class PayloadArchive
{
    private static readonly byte[] Magic = "TBLINST1"u8.ToArray();
    private const uint SupportedFormatVersion = 1;
    internal const int TrailerSize = 100;
    private const int VersionFieldSize = 32;
    private const string VersionPattern = @"\A(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z";

    public const string EntryPoint = "TaskbarLyrics.exe";
    public const string SettingsPage = "Web/Settings/settings.html";
    public const string LegacyTransactionDirectory = ".tbl-update";
    public const long MaximumPackageSize = 512L * 1024 * 1024;
    public const long MaximumExpandedSize = 2L * 1024 * 1024 * 1024;
    public const int MaximumFiles = 10000;

    public static bool IsValidVersion(string? version) =>
        version is { Length: > 0 and <= 32 } &&
        Regex.IsMatch(version, VersionPattern, RegexOptions.CultureInvariant);

    public static int CompareVersions(string left, string right)
    {
        if (!TryParseVersion(left, out var l) || !TryParseVersion(right, out var r))
        {
            throw new InvalidDataException("Invalid semantic version string.");
        }

        var cmp = l.Major.CompareTo(r.Major);
        if (cmp != 0)
        {
            return cmp;
        }

        cmp = l.Minor.CompareTo(r.Minor);
        return cmp != 0 ? cmp : l.Patch.CompareTo(r.Patch);
    }

    public static bool TryParseVersion(string? version, out (int Major, int Minor, int Patch) parsed)
    {
        parsed = default;
        if (!IsValidVersion(version))
        {
            return false;
        }

        var parts = version!.Split('.');
        if (parts.Length != 3 ||
            !int.TryParse(parts[0], out var major) ||
            !int.TryParse(parts[1], out var minor) ||
            !int.TryParse(parts[2], out var patch))
        {
            return false;
        }

        parsed = (major, minor, patch);
        return true;
    }

    public static bool IsProtected(string relative)
    {
        var top = relative.Split('/')[0];
        return top.Equals("Logs", StringComparison.OrdinalIgnoreCase) ||
               top.Equals(LegacyTransactionDirectory, StringComparison.OrdinalIgnoreCase) ||
               top.Equals(InstallTransaction.TransactionDirectoryName, StringComparison.OrdinalIgnoreCase) ||
               top.Equals("Uninstall.exe", StringComparison.OrdinalIgnoreCase) ||
               top.Equals(InstallManifest.FileName, StringComparison.OrdinalIgnoreCase) ||
               top.Equals(InstallManifest.PortableFileName, StringComparison.OrdinalIgnoreCase) ||
               top.Equals("unins000.exe", StringComparison.OrdinalIgnoreCase) ||
               top.Equals("unins000.dat", StringComparison.OrdinalIgnoreCase);
    }

    public static string Contained(string root, string relative)
    {
        if (string.IsNullOrEmpty(relative) || relative.Length > 240 || relative.Contains('\\') ||
            relative.Contains(':') || relative.StartsWith('/') ||
            relative.Split('/').Any(segment =>
                string.IsNullOrEmpty(segment) || segment is "." or ".." ||
                segment.EndsWith('.') || segment.EndsWith(' ') ||
                segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                Regex.IsMatch(segment, @"\A(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
        {
            throw new InvalidDataException($"Invalid archive entry path: {relative}");
        }

        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) +
                       Path.DirectorySeparatorChar;
        var fullPath = Path.GetFullPath(Path.Combine(fullRoot, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!fullPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Archive path escapes root: {relative}");
        }

        var current = new DirectoryInfo(Path.GetDirectoryName(fullPath)!);
        while (current is not null)
        {
            if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Linked directories are not supported.");
            }

            current = current.Parent;
        }

        if (File.Exists(fullPath) && (File.GetAttributes(fullPath) & FileAttributes.ReparsePoint) != 0)
        {
            throw new InvalidDataException("Linked files are not supported.");
        }

        return fullPath;
    }

    public static PayloadMetadata Pack(
        string stubExecutablePath,
        string zipArchivePath,
        string version,
        string outputInstallerPath)
    {
        if (!IsValidVersion(version))
        {
            throw new InvalidDataException($"Invalid version: {version}");
        }

        if (!File.Exists(stubExecutablePath))
        {
            throw new FileNotFoundException("Installer stub executable was not found.", stubExecutablePath);
        }

        if (!File.Exists(zipArchivePath))
        {
            throw new FileNotFoundException("Release ZIP archive was not found.", zipArchivePath);
        }

        var zipInfo = new FileInfo(zipArchivePath);
        if (zipInfo.Length <= 0 || zipInfo.Length > MaximumPackageSize)
        {
            throw new InvalidDataException("Release ZIP archive is empty or exceeds size limits.");
        }

        long uncompressedBytes;
        using (var archive = ZipFile.OpenRead(zipArchivePath))
        {
            var inspectionRoot = Path.Combine(Path.GetTempPath(), "TaskbarLyrics-inspect");
            var entries = ValidateAndEnumerateEntries(archive, version, inspectionRoot, out uncompressedBytes);
            if (entries.Count == 0)
            {
                throw new InvalidDataException("Release ZIP archive contains no installable files.");
            }
        }

        byte[] sha256;
        using (var zipStream = File.OpenRead(zipArchivePath))
        {
            sha256 = SHA256.HashData(zipStream);
        }

        long stubLength;
        using (var stubProbe = File.OpenRead(stubExecutablePath))
        {
            stubLength = TryReadMetadata(stubProbe, out var existing)
                ? existing.PayloadOffset
                : stubProbe.Length;
        }

        if (stubLength <= 0)
        {
            throw new InvalidDataException("Installer stub executable is empty.");
        }

        var outputDir = Path.GetDirectoryName(Path.GetFullPath(outputInstallerPath));
        if (!string.IsNullOrEmpty(outputDir))
        {
            Directory.CreateDirectory(outputDir);
        }

        var tempOutput = outputInstallerPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var output = new FileStream(tempOutput, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920))
            {
                using (var stubStream = File.OpenRead(stubExecutablePath))
                {
                    CopyExactBytes(stubStream, output, stubLength);
                }

                using (var zipStream = File.OpenRead(zipArchivePath))
                {
                    zipStream.CopyTo(output);
                }

                var trailer = BuildTrailer(
                    stubLength,
                    zipInfo.Length,
                    uncompressedBytes,
                    sha256,
                    version);
                output.Write(trailer);
                output.Flush(flushToDisk: true);
            }

            File.Move(tempOutput, outputInstallerPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempOutput);
            throw;
        }

        return new PayloadMetadata(
            SupportedFormatVersion,
            stubLength,
            zipInfo.Length,
            uncompressedBytes,
            sha256,
            version);
    }

    public static bool TryReadMetadata(string executablePath, out PayloadMetadata metadata)
    {
        metadata = default!;
        if (!File.Exists(executablePath))
        {
            return false;
        }

        using var stream = new FileStream(executablePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return TryReadMetadata(stream, out metadata);
    }

    public static bool TryReadMetadata(Stream stream, out PayloadMetadata metadata)
    {
        metadata = default!;
        if (!stream.CanSeek || stream.Length < TrailerSize + 1)
        {
            return false;
        }

        var logicalEnd = ResolveLogicalPackageEnd(stream);
        if (logicalEnd < TrailerSize + 1)
        {
            return false;
        }

        // Authenticode signing aligns appended certificate table on an 8-byte boundary (0..7 padding bytes).
        var maxPadding = logicalEnd < stream.Length ? 7 : 0;
        Span<byte> trailer = stackalloc byte[TrailerSize];

        for (var pad = 0; pad <= maxPadding; pad++)
        {
            var candidateEnd = logicalEnd - pad;
            if (candidateEnd < TrailerSize + 1)
            {
                break;
            }

            stream.Seek(candidateEnd - TrailerSize, SeekOrigin.Begin);
            if (ReadExact(stream, trailer) != TrailerSize)
            {
                continue;
            }

            if (!trailer[..Magic.Length].SequenceEqual(Magic))
            {
                continue;
            }

            var formatVersion = BinaryPrimitives.ReadUInt32LittleEndian(trailer.Slice(8, 4));
            if (formatVersion != SupportedFormatVersion)
            {
                continue;
            }

            var payloadOffset = BinaryPrimitives.ReadUInt64LittleEndian(trailer.Slice(12, 8));
            var payloadLength = BinaryPrimitives.ReadUInt64LittleEndian(trailer.Slice(20, 8));
            var uncompressedBytes = BinaryPrimitives.ReadUInt64LittleEndian(trailer.Slice(28, 8));

            if (payloadOffset == 0 || payloadLength == 0 || payloadLength > (ulong)MaximumPackageSize ||
                uncompressedBytes == 0 || uncompressedBytes > (ulong)MaximumExpandedSize ||
                payloadOffset > (ulong)long.MaxValue || payloadLength > (ulong)long.MaxValue ||
                uncompressedBytes > (ulong)long.MaxValue)
            {
                continue;
            }

            if (payloadOffset + payloadLength + TrailerSize != (ulong)candidateEnd)
            {
                continue;
            }

            var sha256 = trailer.Slice(36, 32).ToArray();
            var versionField = trailer.Slice(68, VersionFieldSize);
            var zeroIndex = versionField.IndexOf((byte)0);
            var versionSlice = zeroIndex >= 0 ? versionField[..zeroIndex] : versionField;
            var version = Encoding.UTF8.GetString(versionSlice);
            if (!IsValidVersion(version))
            {
                continue;
            }

            metadata = new PayloadMetadata(
                formatVersion,
                (long)payloadOffset,
                (long)payloadLength,
                (long)uncompressedBytes,
                sha256,
                version);
            return true;
        }

        return false;
    }

    internal static long ResolveLogicalPackageEnd(Stream stream)
    {
        var fileLength = stream.Length;
        if (fileLength < 0x100)
        {
            return fileLength;
        }

        Span<byte> dos = stackalloc byte[64];
        stream.Seek(0, SeekOrigin.Begin);
        if (ReadExact(stream, dos) != dos.Length || dos[0] != (byte)'M' || dos[1] != (byte)'Z')
        {
            return fileLength;
        }

        var peOffset = BinaryPrimitives.ReadInt32LittleEndian(dos.Slice(60, 4));
        if (peOffset <= 0 || peOffset > fileLength - 24)
        {
            return fileLength;
        }

        Span<byte> peHeader = stackalloc byte[26];
        stream.Seek(peOffset, SeekOrigin.Begin);
        if (ReadExact(stream, peHeader) != peHeader.Length ||
            peHeader[0] != (byte)'P' || peHeader[1] != (byte)'E' || peHeader[2] != 0 || peHeader[3] != 0)
        {
            return fileLength;
        }

        var optionalOffset = (long)peOffset + 24;
        var optMagic = BinaryPrimitives.ReadUInt16LittleEndian(peHeader.Slice(24, 2));
        // Offset of DataDirectory[0] inside IMAGE_OPTIONAL_HEADER32 (96) vs IMAGE_OPTIONAL_HEADER64 (112)
        var dataDirOffset = optMagic switch
        {
            0x010B => 96,
            0x020B => 112,
            _ => 0
        };
        if (dataDirOffset == 0)
        {
            return fileLength;
        }

        // IMAGE_DIRECTORY_ENTRY_SECURITY is index 4 (each entry is 8 bytes: uint32 VirtualAddress/fileOffset + uint32 Size)
        var securityDirOffset = optionalOffset + dataDirOffset + (4 * 8);
        if (securityDirOffset + 8 > fileLength)
        {
            return fileLength;
        }

        Span<byte> certEntry = stackalloc byte[8];
        stream.Seek(securityDirOffset, SeekOrigin.Begin);
        if (ReadExact(stream, certEntry) != 8)
        {
            return fileLength;
        }

        var certOffset = BinaryPrimitives.ReadUInt32LittleEndian(certEntry[..4]);
        var certSize = BinaryPrimitives.ReadUInt32LittleEndian(certEntry.Slice(4, 4));
        if (certOffset == 0 || certSize == 0)
        {
            return fileLength;
        }

        if (certOffset > securityDirOffset && (long)certOffset + certSize == fileLength)
        {
            return certOffset;
        }

        return fileLength;
    }

    public static PayloadMetadata VerifySetup(string installerPath, string? expectedVersion = null)
    {
        if (!TryReadMetadata(installerPath, out var metadata))
        {
            throw new InvalidDataException("Installer payload trailer is missing or corrupted.");
        }

        if (!string.IsNullOrEmpty(expectedVersion) &&
            !string.Equals(metadata.Version, expectedVersion, StringComparison.Ordinal))
        {
            throw new InvalidDataException(
                $"Installer version mismatch: expected {expectedVersion}, found {metadata.Version}.");
        }

        VerifyPayloadHash(installerPath, metadata);

        using var payloadStream = OpenPayloadStream(installerPath, metadata);
        using var archive = new ZipArchive(payloadStream, ZipArchiveMode.Read, leaveOpen: false);
        var inspectionRoot = Path.Combine(Path.GetTempPath(), "TaskbarLyrics-verify");
        ValidateAndEnumerateEntries(archive, metadata.Version, inspectionRoot, out var actualUncompressed);
        if (actualUncompressed != metadata.UncompressedBytes)
        {
            throw new InvalidDataException("Installer uncompressed size metadata mismatch.");
        }

        return metadata;
    }

    public static void VerifyPayloadHash(string installerPath, PayloadMetadata metadata, CancellationToken token = default)
    {
        using var payloadStream = OpenPayloadStream(installerPath, metadata);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read;
        while ((read = payloadStream.Read(buffer, 0, buffer.Length)) > 0)
        {
            token.ThrowIfCancellationRequested();
            sha.AppendData(buffer, 0, read);
        }

        var actual = sha.GetHashAndReset();
        if (!CryptographicOperations.FixedTimeEquals(actual, metadata.PayloadSha256))
        {
            throw new InvalidDataException("Installer payload SHA-256 verification failed.");
        }
    }

    public static Stream OpenPayloadStream(string installerPath, PayloadMetadata metadata)
    {
        var baseStream = new FileStream(
            installerPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            81920);
        return new SubReadStream(baseStream, metadata.PayloadOffset, metadata.PayloadLength);
    }

    public static void ExtractCleanStub(string sourceExecutablePath, string destinationPath)
    {
        var destinationDir = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
        if (!string.IsNullOrEmpty(destinationDir))
        {
            Directory.CreateDirectory(destinationDir);
        }

        using var source = new FileStream(
            sourceExecutablePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete,
            81920);
        var stubLength = TryReadMetadata(source, out var metadata)
            ? metadata.PayloadOffset
            : source.Length;

        source.Seek(0, SeekOrigin.Begin);
        var tempPath = destinationPath + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            using (var target = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920))
            {
                CopyExactBytes(source, target, stubLength);
                target.Flush(flushToDisk: true);
            }

            File.Move(tempPath, destinationPath, overwrite: true);
        }
        catch
        {
            TryDeleteFile(tempPath);
            throw;
        }
    }

    public static IReadOnlyList<(string RelativePath, ZipArchiveEntry Entry)> ValidateAndEnumerateEntries(
        ZipArchive archive,
        string version,
        string destinationRoot,
        out long totalUncompressedBytes)
    {
        if (!IsValidVersion(version))
        {
            throw new InvalidDataException("Invalid target version.");
        }

        var prefix = "TaskbarLyrics-" + version + "/";
        var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        var ordered = new List<(string RelativePath, ZipArchiveEntry Entry)>();
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long total = 0;

        foreach (var entry in archive.Entries)
        {
            var entryName = entry.FullName.Replace('\\', '/');
            if (!entryName.StartsWith(prefix, StringComparison.Ordinal) ||
                ((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidDataException("Invalid package root or linked entry.");
            }

            var relative = entryName[prefix.Length..];
            var isDirectory = entryName.EndsWith('/');
            if (relative.Length == 0 && isDirectory)
            {
                continue;
            }

            if (isDirectory)
            {
                if (entry.Length != 0 || relative.TrimEnd('/').Equals(InstallManifest.PortableFileName, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("Invalid directory entry.");
                }

                _ = Contained(destinationRoot, relative.TrimEnd('/'));
                continue;
            }

            _ = Contained(destinationRoot, relative);
            if (relative.Equals(InstallManifest.PortableFileName, StringComparison.OrdinalIgnoreCase))
            {
                if (entry.Length is <= 0 or > 4 * 1024 * 1024 ||
                    directories.Contains(relative) || files.ContainsKey(relative))
                    throw new InvalidDataException("Invalid portable file manifest.");
                files.Add(relative, entry); // Reserve the path against file/directory collisions.
                continue;
            }
            if (IsProtected(relative))
            {
                throw new InvalidDataException($"Reserved package path: {relative}");
            }

            total = checked(total + entry.Length);
            if (files.Count >= MaximumFiles || entry.Length > MaximumPackageSize || total > MaximumExpandedSize ||
                !TryAddFile(files, directories, relative, entry))
            {
                throw new InvalidDataException("Duplicate entry, conflicting paths, or package exceeds limits.");
            }

            ordered.Add((relative, entry));
        }

        if (!files.ContainsKey(EntryPoint) || !files.ContainsKey(SettingsPage))
        {
            throw new InvalidDataException("Missing required application files in release archive.");
        }

        totalUncompressedBytes = total;
        return ordered;
    }

    private static bool TryAddFile(
        Dictionary<string, ZipArchiveEntry> files,
        HashSet<string> directories,
        string relative,
        ZipArchiveEntry entry)
    {
        if (directories.Contains(relative))
        {
            return false;
        }

        for (var index = relative.IndexOf('/'); index > 0; index = relative.IndexOf('/', index + 1))
        {
            var parent = relative[..index];
            if (files.ContainsKey(parent))
            {
                return false;
            }

            directories.Add(parent);
        }

        return files.TryAdd(relative, entry);
    }

    private static byte[] BuildTrailer(
        long payloadOffset,
        long payloadLength,
        long uncompressedBytes,
        byte[] sha256,
        string version)
    {
        if (sha256.Length != 32)
        {
            throw new ArgumentException("SHA-256 digest must be 32 bytes.", nameof(sha256));
        }

        var versionBytes = Encoding.UTF8.GetBytes(version);
        if (versionBytes.Length > VersionFieldSize)
        {
            throw new InvalidDataException("Version string exceeds trailer limit.");
        }

        var buffer = new byte[TrailerSize];
        Magic.CopyTo(buffer, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(8, 4), SupportedFormatVersion);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(12, 8), (ulong)payloadOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(20, 8), (ulong)payloadLength);
        BinaryPrimitives.WriteUInt64LittleEndian(buffer.AsSpan(28, 8), (ulong)uncompressedBytes);
        sha256.CopyTo(buffer, 36);
        versionBytes.CopyTo(buffer, 68);
        return buffer;
    }

    private static void CopyExactBytes(Stream source, Stream destination, long count)
    {
        var buffer = new byte[81920];
        var remaining = count;
        while (remaining > 0)
        {
            var toRead = (int)Math.Min(buffer.Length, remaining);
            var read = source.Read(buffer, 0, toRead);
            if (read <= 0)
            {
                throw new EndOfStreamException("Unexpected end of stream while reading payload.");
            }

            destination.Write(buffer, 0, read);
            remaining -= read;
        }
    }

    private static int ReadExact(Stream stream, Span<byte> destination)
    {
        var totalRead = 0;
        while (totalRead < destination.Length)
        {
            var read = stream.Read(destination[totalRead..]);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
        }

        return totalRead;
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of temp output.
        }
    }

    private sealed class SubReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _offset;
        private readonly long _length;
        private long _position;

        public SubReadStream(Stream inner, long offset, long length)
        {
            _inner = inner;
            _offset = offset;
            _length = length;
            _inner.Seek(_offset, SeekOrigin.Begin);
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _length;

        public override long Position
        {
            get => _position;
            set => Seek(value, SeekOrigin.Begin);
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var remaining = _length - _position;
            if (remaining <= 0)
            {
                return 0;
            }

            var toRead = (int)Math.Min(count, remaining);
            if (_inner.Position != _offset + _position)
            {
                _inner.Seek(_offset + _position, SeekOrigin.Begin);
            }

            var read = _inner.Read(buffer, offset, toRead);
            _position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => _position + offset,
                SeekOrigin.End => _length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };

            if (target < 0 || target > _length)
            {
                throw new IOException("Attempted to seek outside payload bounds.");
            }

            _position = target;
            _inner.Seek(_offset + _position, SeekOrigin.Begin);
            return _position;
        }

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
