using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using QRCoder;

namespace SpicaKg.Backend.Kugou;



internal static class KugouProtocol
{
    public const string AppId = "3116";
    public const string ClientVersion = "11440";
    public const string UserAgent = "Android15-1070-11083-46-0-DiscoveryDRADProtocol-wifi";

    public const string LiteSalt = "LnT6xpN3khm36zse0QzvmgTZ3waWdRSA";
    public const string V5KeySalt = "185672dd44712f60bb1736df5a377e82";
    public const string WebSalt = "NVPh5oo715z5DIWAeQlhMDsWXXQV4hwt";

    public const string Gateway = "https://gateway.kugou.com";
    public const string LoginHost = "http://login.user.kugou.com";
    public const string LoginRouter = "login.user.kugou.com";
    public const string DailyRouter = "everydayrec.service.kugou.com";
    public const string WebHost = "https://login-user.kugou.com";
    public const string DeletePlaylistRouter = "cloudlist.service.kugou.com";

    
    
    public const string QrText = "https://h5.kugou.com/apps/loginQRCode/html/index.html?appid=3116&";

    internal const string T1Key = "5e4ef500e9597fe004bd09a46d8add98";
    internal const string T1Iv = "04bd09a46d8add98";
    private const string T2Key = "fd14b35e3f81af3817a20ae7adae7020";
    private const string T2Iv = "17a20ae7adae7020";
    private const string T2FixedHash = "0f607264fc6318a92b9e13c65db7cd3c";
    private const string AppKey = "c24f74ca2820225badc01946dba4fdf7";
    private const string AppIv = "adc01946dba4fdf7";
    internal const string T3 = "MCwwLDAsMCwwLDAsMCwwLDA=";

    private const string LiteRsaPem = "-----BEGIN PUBLIC KEY-----\nMIGfMA0GCSqGSIb3DQEBAQUAA4GNADCBiQKBgQDECi0Np2UR87scwrvTr72L6oO01rBbbBPriSDFPxr3Z5syug0O24QyQO8bg27+0+4kBzTBTBOZ/WWU0WryL1JSXRTXLgFVxtzIY41Pe7lPOgsfTCn5kZcvKhYKJesKnnJDNr5/abvTGf+rHG3YRwsCHcQ08/q6ifSioBszvb3QiwIDAQAB\n-----END PUBLIC KEY-----";

    private const string RandomChars = "1234567890ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    

    public static byte[] RandomBytes(int count)
    {
        byte[] buffer = new byte[count];
        RandomNumberGenerator.Fill(buffer);
        return buffer;
    }

    public static string RandomString(int length)
    {
        byte[] bytes = RandomBytes(length);
        var chars = new char[length];
        for (int i = 0; i < length; i++) chars[i] = RandomChars[bytes[i] % RandomChars.Length];
        return new string(chars);
    }

    public static string Md5Hex(ReadOnlySpan<byte> data)
    {
        Span<byte> hash = stackalloc byte[16];
        MD5.HashData(data, hash);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    
    public static string Md5Str(string text)
        => text.Length == 0 ? "" : Md5Hex(Encoding.UTF8.GetBytes(text));

    
    public static string CalcMid(string guid)
    {
        string hex = Md5Str(guid);
        if (hex.Length == 0) return "0";
        return BigInteger.Parse("0" + hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture)
            .ToString(CultureInfo.InvariantCulture);
    }

    
    public static string PercentEncode(string value)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        var builder = new StringBuilder(bytes.Length);
        foreach (byte b in bytes)
        {
            if (b is >= (byte)'A' and <= (byte)'Z'
                or >= (byte)'a' and <= (byte)'z'
                or >= (byte)'0' and <= (byte)'9'
                or (byte)'-' or (byte)'.' or (byte)'_' or (byte)'~')
            {
                builder.Append((char)b);
            }
            else
            {
                builder.Append('%');
                builder.Append("0123456789ABCDEF"[b >> 4]);
                builder.Append("0123456789ABCDEF"[b & 0xF]);
            }
        }
        return builder.ToString();
    }

    public static string ValueText(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => value.GetString() ?? "",
        JsonValueKind.Number => value.GetRawText(),
        JsonValueKind.Null or JsonValueKind.Undefined => "",
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => KugouJson.Canonical(value),
    };

    

    public static string AesEncrypt(string data, string key, string iv)
    {
        using var aes = CreateAes(key, iv);
        using var encryptor = aes.CreateEncryptor();
        byte[] plain = Encoding.UTF8.GetBytes(data);
        byte[] cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);
        return Convert.ToHexString(cipher).ToLowerInvariant();
    }

    public static string AesDecrypt(string hexData, string key, string iv)
    {
        byte[] cipher = Convert.FromHexString(hexData);
        using var aes = CreateAes(key, iv);
        using var decryptor = aes.CreateDecryptor();
        byte[] plain = decryptor.TransformFinalBlock(cipher, 0, cipher.Length);
        return StrictUtf8.GetString(plain);
    }

    private static Aes CreateAes(string key, string iv)
    {
        var aes = Aes.Create();
        aes.Key = Encoding.UTF8.GetBytes(key);
        aes.IV = Encoding.UTF8.GetBytes(iv);
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        return aes;
    }

    
    public static (string Cipher, string TempKey) AesEncryptRandom(string data)
    {
        string temp = RandomString(16).ToLowerInvariant();
        string key = Md5Str(temp);
        return (AesEncrypt(data, key, key[16..]), temp);
    }

    public static string? TryAesDecryptRandom(string hexData, string tempKey)
    {
        string key = Md5Str(tempKey);
        if (key.Length < 32) return null;
        try
        {
            return AesDecrypt(hexData, key, key[16..]);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or DecoderFallbackException or ArgumentException)
        {
            return null;
        }
    }

    public static string T1(string lastT1, long ms)
        => AesEncrypt(lastT1 + "|" + ms.ToString(CultureInfo.InvariantCulture), T1Key, T1Iv);

    public static string T2(string guid, string mac, string dev, long ms)
        => AesEncrypt(guid + "|" + T2FixedHash + "|" + mac + "|" + dev + "|" + ms.ToString(CultureInfo.InvariantCulture), T2Key, T2Iv);

    public static string P3Encrypt(long ms, string token)
    {
        string json = KugouJson.Build(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("clienttime", ms / 1000);
            writer.WriteString("token", token);
            writer.WriteEndObject();
        });
        return AesEncrypt(json, AppKey, AppIv);
    }

    public static (string Cipher, string Key) PlaylistAesEncrypt(string json)
    {
        string key = RandomString(6).ToLowerInvariant();
        string md5 = Md5Str(key);
        using var aes = CreatePlaylistAes(md5);
        using var encryptor = aes.CreateEncryptor();
        byte[] plain = Encoding.UTF8.GetBytes(json);
        byte[] cipher = encryptor.TransformFinalBlock(plain, 0, plain.Length);
        return (Convert.ToBase64String(cipher), key);
    }

    private static Aes CreatePlaylistAes(string md5)
    {
        
        byte[] ascii = Encoding.ASCII.GetBytes(md5);
        var aes = Aes.Create();
        aes.Key = ascii[..16];
        aes.IV = ascii[16..32];
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        return aes;
    }

    public static bool TryPlaylistAesDecrypt(byte[] bytes, string key, out string plain)
    {
        plain = "";
        try
        {
            using var aes = CreatePlaylistAes(Md5Str(key));
            using var decryptor = aes.CreateDecryptor();
            plain = StrictUtf8.GetString(decryptor.TransformFinalBlock(bytes, 0, bytes.Length));
            return true;
        }
        catch (Exception ex) when (ex is CryptographicException or DecoderFallbackException or ArgumentException)
        {
            return false;
        }
    }

    
    public static JsonDocument PlaylistDecryptResponse(byte[] bytes, string key)
    {
        if (TryPlaylistAesDecrypt(bytes, key, out string plain) && TryParseJson(plain, out JsonDocument? decrypted))
            return decrypted!;

        string text = Encoding.UTF8.GetString(bytes);
        if (TryParseJson(text, out JsonDocument? outer))
        {
            string? encrypted = null;
            var root = outer!.RootElement;
            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String)
            {
                encrypted = data.GetString();
            }
            else if (root.ValueKind == JsonValueKind.String)
            {
                encrypted = root.GetString();
            }
            if (!string.IsNullOrEmpty(encrypted))
            {
                try
                {
                    byte[] raw = Convert.FromBase64String(encrypted);
                    if (TryPlaylistAesDecrypt(raw, key, out string inner) && TryParseJson(inner, out JsonDocument? decoded))
                    {
                        outer.Dispose();
                        return decoded!;
                    }
                }
                catch (FormatException)
                {
                }
            }
            return outer;
        }
        string preview = text.Length > 200 ? text[..200] : text;
        throw new BackendException($"non-json response: {preview}");
    }

    private static bool TryParseJson(string text, out JsonDocument? document)
    {
        try
        {
            document = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException)
        {
            document = null;
            return false;
        }
    }

    

    private static readonly Lazy<RSA> RsaPublic = new(() =>
    {
        var rsa = RSA.Create();
        rsa.ImportFromPem(LiteRsaPem);
        return rsa;
    });

    private static readonly Lazy<RSAParameters> RsaParameters = new(() => RsaPublic.Value.ExportParameters(false));

    
    public static string RsaEncryptRaw(byte[] data)
    {
        if (data.Length > 128) throw new BackendException("rsa payload too long");
        var parameters = RsaParameters.Value;
        var block = new byte[128];
        data.CopyTo(block, 0);
        var message = new BigInteger(block, isUnsigned: true, isBigEndian: true);
        var exponent = new BigInteger(parameters.Exponent!, isUnsigned: true, isBigEndian: true);
        var modulus = new BigInteger(parameters.Modulus!, isUnsigned: true, isBigEndian: true);
        var cipher = BigInteger.ModPow(message, exponent, modulus);
        byte[] value = cipher.ToByteArray(isUnsigned: true, isBigEndian: true);
        byte[] output = new byte[128];
        value.CopyTo(output, 128 - value.Length);
        return Convert.ToHexString(output).ToLowerInvariant();
    }

    
    public static string RsaEncryptPkcs1(byte[] data)
    {
        if (data.Length > 128 - 11) throw new BackendException("rsa payload too long");
        byte[] cipher = RsaPublic.Value.Encrypt(data, RSAEncryptionPadding.Pkcs1);
        return Convert.ToHexString(cipher).ToLowerInvariant();
    }

    

    
    public static string SignRegister(List<(string Key, string Value)> parameters)
    {
        var values = new List<string>(parameters.Count);
        for (int i = 0; i < parameters.Count; i++) values.Add(parameters[i].Value);
        values.Sort(StringComparer.Ordinal);
        return Md5Str("1014" + string.Concat(values) + "1014");
    }

    public static string Sign(string salt, List<(string Key, string Value)> parameters, string body)
    {
        
        var order = new int[parameters.Count];
        for (int i = 0; i < order.Length; i++) order[i] = i;
        Array.Sort(order, (a, b) =>
        {
            int byKey = string.CompareOrdinal(parameters[a].Key, parameters[b].Key);
            return byKey != 0 ? byKey : a.CompareTo(b);
        });

        var text = new StringBuilder(256);
        text.Append(salt);
        foreach (int index in order)
        {
            text.Append(parameters[index].Key).Append('=').Append(parameters[index].Value);
        }
        if (body.Length > 0) text.Append(body);
        text.Append(salt);
        return Md5Str(text.ToString());
    }

    

    
    public static (int Size, string Modules) QrMatrix(string text)
    {
        try
        {
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
            var matrix = data.ModuleMatrix;
            
            const int quiet = 4;
            int size = matrix.Count - quiet * 2;
            if (size <= 0 || matrix[0].Count != matrix.Count)
                throw new BackendException("qr: invalid matrix");
            var modules = new StringBuilder(size * size);
            for (int row = 0; row < size; row++)
            {
                var line = matrix[row + quiet];
                for (int col = 0; col < size; col++) modules.Append(line[col + quiet] ? '1' : '0');
            }
            return (size, modules.ToString());
        }
        catch (BackendException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new BackendException($"qr: {ex.Message}");
        }
    }

    

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        return table;
    }

    private static uint Crc32(ReadOnlySpan<byte> first, ReadOnlySpan<byte> second)
    {
        uint crc = 0xFFFFFFFFu;
        crc = AppendCrc(crc, first);
        crc = AppendCrc(crc, second);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint AppendCrc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (byte b in data) crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }

    private static void WriteChunk(Stream output, ReadOnlySpan<byte> kind, ReadOnlySpan<byte> data)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(buffer, (uint)data.Length);
        output.Write(buffer);
        output.Write(kind);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(buffer, Crc32(kind, data));
        output.Write(buffer);
    }

    
    public static byte[] EncodePng(int width, int height, byte[] rgba)
    {
        int stride = width * 4;
        if (rgba.Length < stride * height) throw new ArgumentException("rgba buffer too small");
        byte[] raw = new byte[(stride + 1) * height];
        for (int y = 0; y < height; y++)
        {
            int rowStart = y * stride;
            int target = y * (stride + 1);
            raw[target] = 4; 
            for (int x = 0; x < stride; x++)
            {
                byte left = x >= 4 ? rgba[rowStart + x - 4] : (byte)0;
                byte up = y > 0 ? rgba[rowStart - stride + x] : (byte)0;
                byte upLeft = x >= 4 && y > 0 ? rgba[rowStart - stride + x - 4] : (byte)0;
                int estimate = left + up - upLeft;
                int dl = Math.Abs(estimate - left);
                int du = Math.Abs(estimate - up);
                int dc = Math.Abs(estimate - upLeft);
                byte predictor = dl <= du && dl <= dc ? left : du <= dc ? up : upLeft;
                raw[target + 1 + x] = (byte)(rgba[rowStart + x] - predictor);
            }
        }

        using var compressed = new MemoryStream(raw.Length / 4 + 64);
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw, 0, raw.Length);
        }

        using var output = new MemoryStream((int)compressed.Length + 64);
        output.Write(PngSignature);
        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8; 
        header[9] = 6; 
        WriteChunk(output, "IHDR"u8, header);
        WriteChunk(output, "IDAT"u8, compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        WriteChunk(output, "IEND"u8, ReadOnlySpan<byte>.Empty);
        return output.ToArray();
    }

    
    public static bool IsJpeg(byte[] bytes)
        => bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF;

    public static bool IsPng(byte[] bytes)
        => bytes.Length > 33
            && bytes.AsSpan(0, 8).SequenceEqual(PngSignature)
            && bytes[8] == 0 && bytes[9] == 0 && bytes[10] == 0 && bytes[11] == 13
            && bytes.AsSpan(12, 4).SequenceEqual("IHDR"u8);

    public static bool IsPlainRgbaPng(byte[] bytes)
        => IsPng(bytes)
            && bytes[24] == 8
            && bytes[25] == 6
            && bytes[28] == 0;

    public static bool IsSupportedCover(byte[] bytes)
        => IsPng(bytes) || IsJpeg(bytes);
}



internal static class KugouJson
{
    private static readonly JsonWriterOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
    };

    public static string Canonical(JsonElement element)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer, Options)) Write(writer, element);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static string Build(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer, Options)) write(writer);
        using var document = JsonDocument.Parse(buffer.WrittenMemory);
        return Canonical(document.RootElement);
    }

    private static void Write(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                var properties = new List<(string Name, JsonElement Value)>();
                foreach (var property in element.EnumerateObject()) properties.Add((property.Name, property.Value));
                properties.Sort(static (a, b) => string.CompareOrdinal(a.Name, b.Name));
                foreach (var (name, value) in properties)
                {
                    writer.WritePropertyName(name);
                    Write(writer, value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray()) Write(writer, item);
                writer.WriteEndArray();
                break;
            case JsonValueKind.String:
                writer.WriteStringValue(element.GetString());
                break;
            case JsonValueKind.Number:
                writer.WriteRawValue(element.GetRawText(), skipInputValidation: true);
                break;
            case JsonValueKind.True:
                writer.WriteBooleanValue(true);
                break;
            case JsonValueKind.False:
                writer.WriteBooleanValue(false);
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }
}
