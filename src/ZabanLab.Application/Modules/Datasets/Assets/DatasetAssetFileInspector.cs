using System.Text;
using ZabanLab.Application.Common.Exceptions;
using ZabanLab.Application.Modules.Datasets.Contracts;
using ZabanLab.Application.Modules.Datasets.Versions;
using ZabanLab.Domain.Modules.Datasets;

namespace ZabanLab.Application.Modules.Datasets.Assets;

internal sealed record InspectedDatasetAsset(
    string FileName,
    string Extension,
    string ContentType,
    long SizeBytes);

/// <summary>
/// Sanitizes the display name and validates upload content before IFileStorage saves it.
/// No user file name ever becomes a path.
/// </summary>
internal static class DatasetAssetFileInspector
{
    private static readonly IReadOnlyDictionary<string, string> ContentTypes =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [".csv"] = "text/csv; charset=utf-8",
            [".tsv"] = "text/tab-separated-values; charset=utf-8",
            [".json"] = "application/json",
            [".jsonl"] = "application/x-ndjson",
            [".txt"] = "text/plain; charset=utf-8",
            [".md"] = "text/markdown; charset=utf-8",
            [".zip"] = "application/zip"
        };

    private static readonly IReadOnlyDictionary<DatasetAssetType, HashSet<string>> ExtensionsByType =
        new Dictionary<DatasetAssetType, HashSet<string>>
        {
            [DatasetAssetType.CorpusFile] =
                new([".csv", ".tsv", ".json", ".jsonl", ".txt"], StringComparer.OrdinalIgnoreCase),
            [DatasetAssetType.MetadataFile] =
                new([".json", ".csv", ".tsv", ".txt"], StringComparer.OrdinalIgnoreCase),
            [DatasetAssetType.Documentation] =
                new([".md", ".txt"], StringComparer.OrdinalIgnoreCase),
            [DatasetAssetType.Archive] =
                new([".zip"], StringComparer.OrdinalIgnoreCase),
            [DatasetAssetType.Other] =
                new([".txt", ".md"], StringComparer.OrdinalIgnoreCase)
        };

    public static async Task<InspectedDatasetAsset> InspectAsync(
        DatasetAssetType assetType,
        string? fileName,
        Stream content,
        DatasetAssetUploadOptions options,
        CancellationToken cancellationToken)
    {
        if (!Enum.IsDefined(assetType) || !ExtensionsByType.ContainsKey(assetType))
        {
            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["AssetType"] = ["Unknown dataset asset type."]
            });
        }

        if (options.MaxFileSizeBytes <= 0)
        {
            throw new RequestValidationException(new Dictionary<string, string[]>
            {
                ["File"] = ["The configured upload size limit must be greater than zero."]
            });
        }

        if (content is null || !content.CanSeek)
        {
            throw InvalidFile("The upload stream must be readable from the start.");
        }

        var sanitizedFileName = SanitizeFileName(fileName);
        var extension = ExtractExtension(sanitizedFileName);

        if (!ExtensionsByType[assetType].Contains(extension))
        {
            throw InvalidFile(
                $"The {assetType} asset type does not allow the '{extension}' extension.");
        }

        var configuredExtensions = options.AllowedExtensions;
        if (!configuredExtensions.Any(candidate =>
                string.Equals(candidate, extension, StringComparison.OrdinalIgnoreCase)))
        {
            throw InvalidFile($"The '{extension}' extension is not allowed by upload configuration.");
        }

        var contentType = ContentTypes[extension];
        var start = content.Position;

        if (extension == ".zip")
        {
            await InspectZipAsync(content, options.MaxFileSizeBytes, cancellationToken);
        }
        else
        {
            await InspectTextAsync(content, extension, options.MaxFileSizeBytes, cancellationToken);
        }

        var sizeBytes = content.Position - start;
        content.Position = start;

        return new InspectedDatasetAsset(
            sanitizedFileName,
            extension,
            contentType,
            sizeBytes);
    }

    private static async Task InspectTextAsync(
        Stream content,
        string extension,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        var bounded = new BoundedReadStream(content, maxBytes);
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        try
        {
            using var reader = new StreamReader(
                bounded,
                encoding,
                detectEncodingFromByteOrderMarks: false,
                bufferSize: 4096,
                leaveOpen: true);

            var buffer = new char[4096];
            var sawNonWhitespace = false;
            var firstCharacter = true;
            var firstNonWhitespace = '\0';
            int read;

            while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
            {
                for (var index = 0; index < read; index++)
                {
                    var character = buffer[index];

                    if (firstCharacter)
                    {
                        firstCharacter = false;

                        if (character == '\uFEFF')
                        {
                            continue;
                        }
                    }

                    if (DatasetVersionValidationEngine.ContainsDisallowedControlCharacter(
                            character.ToString()))
                    {
                        throw InvalidFile(
                            "The file contains a NUL or disallowed control character.");
                    }

                    if (!sawNonWhitespace && !char.IsWhiteSpace(character))
                    {
                        sawNonWhitespace = true;
                        firstNonWhitespace = character;
                    }
                }
            }

            if (bounded.BytesRead == 0)
            {
                throw InvalidFile("An empty file is not allowed.");
            }

            if (extension is ".json" or ".jsonl" &&
                (!sawNonWhitespace || firstNonWhitespace is not ('{' or '[')))
            {
                throw InvalidFile(
                    "JSON and JSONL files must start with '{' or '[' after optional whitespace.");
            }
        }
        catch (DecoderFallbackException)
        {
            throw InvalidFile("The file must be valid strict UTF-8 text.");
        }
    }

    private static async Task InspectZipAsync(
        Stream content,
        long maxBytes,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        var header = new byte[4];
        var headerCount = 0;
        long total = 0;
        int read;

        while ((read = await content.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
        {
            total += read;

            if (total > maxBytes)
            {
                throw InvalidFile(
                    $"The file exceeds the configured maximum size of {maxBytes} bytes.");
            }

            for (var index = 0; index < read && headerCount < header.Length; index++)
            {
                header[headerCount++] = buffer[index];
            }
        }

        if (total == 0)
        {
            throw InvalidFile("An empty file is not allowed.");
        }

        var isZipMagic =
            headerCount == 4 &&
            header[0] == 0x50 &&
            header[1] == 0x4B &&
            ((header[2] == 0x03 && header[3] == 0x04) ||
             (header[2] == 0x05 && header[3] == 0x06));

        if (!isZipMagic)
        {
            throw InvalidFile("The file is not a valid ZIP archive.");
        }
    }

    private static string SanitizeFileName(string? fileName)
    {
        var raw = fileName ?? string.Empty;
        var separatorIndex = raw.LastIndexOfAny(['/', '\\']);
        if (separatorIndex >= 0)
        {
            raw = raw[(separatorIndex + 1)..];
        }

        var cleaned = new string(raw.Where(character => !char.IsControl(character)).ToArray()).Trim();

        if (cleaned.Length == 0 || cleaned is "." or "..")
        {
            throw InvalidFile("A valid file name is required.");
        }

        if (cleaned.Length > DatasetAsset.FileNameMaxLength)
        {
            throw InvalidFile(
                $"A file name cannot be longer than {DatasetAsset.FileNameMaxLength} characters.");
        }

        return cleaned;
    }

    private static string ExtractExtension(string fileName)
    {
        var dotIndex = fileName.LastIndexOf('.');

        if (dotIndex <= 0 || dotIndex == fileName.Length - 1)
        {
            throw InvalidFile("A file extension is required.");
        }

        var extension = fileName[dotIndex..].ToLowerInvariant();
        var extensionBody = extension.AsSpan(1);

        if (extensionBody.Length is < 1 or > 10 ||
            !extensionBody.ToArray().All(char.IsAsciiLetterOrDigit))
        {
            throw InvalidFile("The file extension is not valid.");
        }

        return extension;
    }

    private static RequestValidationException InvalidFile(string message) =>
        new(new Dictionary<string, string[]>
        {
            ["File"] = [message]
        });

    private sealed class BoundedReadStream : Stream
    {
        private readonly Stream _inner;
        private readonly long _maxBytes;

        public BoundedReadStream(Stream inner, long maxBytes)
        {
            _inner = inner;
            _maxBytes = maxBytes;
        }

        public long BytesRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var requestCount = LimitRequest(count);
            var read = _inner.Read(buffer, offset, requestCount);

            if (read == 0 && requestCount == 0)
            {
                return 0;
            }

            BytesRead += read;

            if (BytesRead > _maxBytes)
            {
                throw InvalidFile(
                    $"The file exceeds the configured maximum size of {_maxBytes} bytes.");
            }

            return read;
        }

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            var requestCount = LimitRequest(buffer.Length);
            var read = await _inner.ReadAsync(buffer[..requestCount], cancellationToken);

            if (read == 0 && requestCount == 0)
            {
                return 0;
            }

            BytesRead += read;

            if (BytesRead > _maxBytes)
            {
                throw InvalidFile(
                    $"The file exceeds the configured maximum size of {_maxBytes} bytes.");
            }

            return read;
        }

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        private int LimitRequest(int requested)
        {
            var allowed = _maxBytes - BytesRead;

            if (allowed < 0)
            {
                return 0;
            }

            if (allowed >= requested)
            {
                return requested;
            }

            return (int)Math.Min(requested, allowed + 1);
        }
    }
}
