using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace TimeLeaf;

internal static class EncryptedBackup
{
    private const int Iterations = 210_000;
    private const long MaxArchiveBytes = 256L * 1024 * 1024;
    private const int MaxEntries = 10_000;
    private sealed class Envelope
    {
        public string Format { get; set; } = "";
        public int Version { get; set; }
        public string Protection { get; set; } = "";
        public string Kdf { get; set; } = "";
        public int Iterations { get; set; }
        public string Salt { get; set; } = "";
        public string Nonce { get; set; } = "";
        public string Tag { get; set; } = "";
        public string Data { get; set; } = "";
    }

    // v2: AES-256-GCM with a random 256-bit key protected by Windows DPAPI.
    // Other programs reading the backup file only see ciphertext, but the user
    // never has to type a password. The key stays in the current user's profile.
    public static byte[] Protect(byte[] archive, byte[] key)
    {
        if (archive == null || archive.Length == 0) throw new ArgumentException("没有可备份的数据。");
        if (key == null || key.Length != 32) throw new ArgumentException("备份密钥无效。");
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[archive.Length];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, archive, cipher, tag);
        var envelope = new Envelope
        {
            Format = "TimeLeafBackup", Version = 2, Protection = "DPAPI-AES-256-GCM",
            Nonce = Convert.ToBase64String(nonce), Tag = Convert.ToBase64String(tag), Data = Convert.ToBase64String(cipher)
        };
        return JsonSerializer.SerializeToUtf8Bytes(envelope);
    }

    public static byte[] Unprotect(byte[] file, byte[] key)
    {
        if (key == null || key.Length != 32) throw new InvalidDataException("备份密钥无效或不存在。");
        var envelope = ReadEnvelope(file);
        if (envelope.Version != 2 || envelope.Protection != "DPAPI-AES-256-GCM")
            throw new InvalidDataException("不是当前格式的加密备份。");
        var nonce = Decode(envelope.Nonce);
        var tag = Decode(envelope.Tag);
        var cipher = Decode(envelope.Data);
        if (nonce.Length != 12 || tag.Length != 16) throw new InvalidDataException("备份文件头部无效。");
        var plain = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return plain;
        }
        catch (CryptographicException) { throw new InvalidDataException("备份无法解密：当前 Windows 用户的备份密钥不匹配，或文件已损坏。"); }
    }

    public static bool IsPasswordProtected(byte[] file)
    {
        try { return ReadEnvelope(file).Version == 1; }
        catch (Exception ex) when (ex is InvalidDataException) { return false; }
    }

    public static byte[] UnprotectWithPassword(byte[] file, string password)
    {
        if (string.IsNullOrEmpty(password)) throw new InvalidDataException("旧版备份需要原备份密码。");
        var envelope = ReadEnvelope(file);
        if (envelope.Version != 1 || envelope.Kdf != "PBKDF2-SHA256" || envelope.Iterations is < 100_000 or > 1_000_000)
            throw new InvalidDataException("不支持的旧版备份格式。");
        var salt = Decode(envelope.Salt);
        var nonce = Decode(envelope.Nonce);
        var tag = Decode(envelope.Tag);
        var cipher = Decode(envelope.Data);
        if (salt.Length != 16 || nonce.Length != 12 || tag.Length != 16)
            throw new InvalidDataException("备份文件头部无效。");
        var plain = new byte[cipher.Length];
        try
        {
            var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, envelope.Iterations, HashAlgorithmName.SHA256, 32);
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain);
            return plain;
        }
        catch (CryptographicException) { throw new InvalidDataException("旧版备份密码错误，或文件已损坏。"); }
    }

    public static byte[] ProtectWithPassword(byte[] archive, string password)
    {
        if (archive == null || archive.Length == 0) throw new ArgumentException("没有可备份的数据。");
        if (string.IsNullOrEmpty(password)) throw new ArgumentException("备份密码不能为空。");
        var salt = RandomNumberGenerator.GetBytes(16);
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        var cipher = new byte[archive.Length];
        using (var aes = new AesGcm(key, 16)) aes.Encrypt(nonce, archive, cipher, tag);
        var envelope = new Envelope
        {
            Format = "TimeLeafBackup", Version = 1, Kdf = "PBKDF2-SHA256", Iterations = Iterations,
            Salt = Convert.ToBase64String(salt), Nonce = Convert.ToBase64String(nonce),
            Tag = Convert.ToBase64String(tag), Data = Convert.ToBase64String(cipher)
        };
        return JsonSerializer.SerializeToUtf8Bytes(envelope);
    }

    private static Envelope ReadEnvelope(byte[] file)
    {
        if (file == null || file.Length == 0 || file.Length > MaxArchiveBytes * 2)
            throw new InvalidDataException("备份文件无效。");
        Envelope? envelope;
        try { envelope = JsonSerializer.Deserialize<Envelope>(file); }
        catch (JsonException) { throw new InvalidDataException("备份文件格式无效。"); }
        if (envelope == null || envelope.Format != "TimeLeafBackup" || envelope.Version is not (1 or 2))
            throw new InvalidDataException("不支持的备份文件格式或版本。");
        return envelope;
    }

    private static byte[] Decode(string value)
    {
        try { return Convert.FromBase64String(value); }
        catch (FormatException) { throw new InvalidDataException("备份文件内容不完整。"); }
    }

    public static byte[] CreateArchive(IEnumerable<KeyValuePair<string, string>> files)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, true))
        {
            foreach (var pair in files)
            {
                var name = Normalize(pair.Key);
                if (!Allowed(name)) throw new InvalidDataException("存在不支持备份的文件：" + name);
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                using var stream = entry.Open();
                using var input = new FileStream(pair.Value, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                input.CopyTo(stream);
            }
        }
        if (output.Length > MaxArchiveBytes) throw new InvalidDataException("备份数据过大，无法生成。");
        return output.ToArray();
    }

    public static Dictionary<string, byte[]> ReadArchive(byte[] archive)
    {
        var result = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        long total = 0;
        try
        {
            using var input = new MemoryStream(archive, false);
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            if (zip.Entries.Count == 0 || zip.Entries.Count > MaxEntries) throw new InvalidDataException("备份内容数量无效。");
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal)) continue;
                var name = Normalize(entry.FullName);
                if (!Allowed(name) || result.ContainsKey(name)) throw new InvalidDataException("备份包含不支持或重复的文件：" + name);
                if (entry.Length > MaxArchiveBytes || total + entry.Length > MaxArchiveBytes)
                    throw new InvalidDataException("备份解压后过大。");
                using var stream = entry.Open();
                using var memory = new MemoryStream();
                stream.CopyTo(memory);
                total += memory.Length;
                result[name] = memory.ToArray();
            }
            return result;
        }
        catch (InvalidDataException) { throw; }
        catch (Exception ex) when (ex is IOException or FormatException) { throw new InvalidDataException("备份内容损坏或不完整。"); }
    }

    public static Dictionary<string, string> CollectFiles(IEnumerable<string> roots)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var stamps = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        void Add(string root, string file, string relative)
        {
            try
            {
                var stamp = File.GetLastWriteTimeUtc(file);
                if (result.TryGetValue(relative, out var old) && stamps[relative] >= stamp) return;
                result[relative] = file; stamps[relative] = stamp;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            foreach (var file in Directory.EnumerateFiles(root))
            {
                var name = Path.GetFileName(file);
                if (IsDailyLog(name) || name.Equals("appearance.txt", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("preferences.json", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("wallpaper.jpg", StringComparison.OrdinalIgnoreCase))
                    Add(root, file, name);
            }
            var catalog = Path.Combine(root, "AppCatalog");
            if (Directory.Exists(catalog))
                foreach (var file in Directory.EnumerateFiles(catalog, "*", SearchOption.TopDirectoryOnly))
                {
                    var ext = Path.GetExtension(file);
                    if (ext.Equals(".json", StringComparison.OrdinalIgnoreCase) || ext.Equals(".png", StringComparison.OrdinalIgnoreCase))
                        Add(root, file, "AppCatalog/" + Path.GetFileName(file));
                }
        }
        return result;
    }

    public static string WriteAutoBackup(string backupDir, Dictionary<string, string> files, byte[] key, int keep, DateTime utcNow)
    {
        Directory.CreateDirectory(backupDir);
        var encrypted = Protect(CreateArchive(files), key);
        var stem = "timeleaf-auto-" + utcNow.ToLocalTime().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(backupDir, stem + ".tleaf");
        for (int i = 1; File.Exists(path); i++) path = Path.Combine(backupDir, stem + "-" + i + ".tleaf");
        var temp = path + ".tmp";
        try { File.WriteAllBytes(temp, encrypted); File.Move(temp, path, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        Prune(backupDir, keep);
        return path;
    }

    public static int Prune(string backupDir, int keep)
    {
        if (!Directory.Exists(backupDir)) return 0;
        keep = Math.Max(1, keep);
        var old = Directory.EnumerateFiles(backupDir, "timeleaf-auto-*.tleaf").Select(file => new FileInfo(file))
            .OrderByDescending(f => f.LastWriteTimeUtc).ThenByDescending(f => f.Name, StringComparer.OrdinalIgnoreCase).Skip(keep).ToArray();
        foreach (var file in old) { try { file.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        return old.Length;
    }

    public static void Restore(string dataRoot, Dictionary<string, byte[]> files)
    {
        Directory.CreateDirectory(dataRoot);
        var rollback = Path.Combine(dataRoot, ".restore-" + Guid.NewGuid().ToString("N"));
        var moved = new List<(string From, string To)>();
        var written = new List<string>();
        try
        {
            Directory.CreateDirectory(rollback);
            void MoveIfExists(string relative)
            {
                var source = Path.Combine(dataRoot, relative.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(source) && !Directory.Exists(source)) return;
                var target = Path.Combine(rollback, relative.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (Directory.Exists(source)) Directory.Move(source, target);
                else File.Move(source, target);
                moved.Add((source, target));
            }
            foreach (var file in Directory.Exists(dataRoot) ? Directory.EnumerateFiles(dataRoot).ToArray() : Array.Empty<string>())
            {
                var name = Path.GetFileName(file);
                if (IsDailyLog(name) || name.Equals("appearance.txt", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("preferences.json", StringComparison.OrdinalIgnoreCase) ||
                    name.Equals("wallpaper.jpg", StringComparison.OrdinalIgnoreCase)) MoveIfExists(name);
            }
            MoveIfExists("AppCatalog");
            foreach (var pair in files)
            {
                var target = Path.Combine(dataRoot, pair.Key.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.WriteAllBytes(target, pair.Value);
                written.Add(target);
            }
            foreach (var cache in Directory.EnumerateFiles(dataRoot, "*.summary").ToArray())
                try { File.Delete(cache); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            try { Directory.Delete(rollback, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        catch
        {
            foreach (var file in written) try { if (File.Exists(file)) File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            foreach (var pair in moved.AsEnumerable().Reverse())
            {
                try
                {
                    if (Directory.Exists(pair.To)) Directory.Move(pair.To, pair.From);
                    else if (File.Exists(pair.To)) File.Move(pair.To, pair.From, true);
                }
                catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            try { if (Directory.Exists(rollback)) Directory.Delete(rollback, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            throw;
        }
    }

    private static bool IsDailyLog(string name) =>
        name.Length == 14 && name.EndsWith(".log", StringComparison.OrdinalIgnoreCase) &&
        DateTime.TryParseExact(name[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    private static string Normalize(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || relative.StartsWith("/") || relative.StartsWith("\\") || relative.Contains(':'))
            throw new InvalidDataException("备份中的文件路径无效。");
        var parts = relative.Replace('\\', '/').Split('/');
        if (parts.Any(p => p.Length == 0 || p == "." || p == "..")) throw new InvalidDataException("备份中的文件路径无效。");
        return string.Join("/", parts);
    }

    private static bool Allowed(string relative)
    {
        if (!relative.Contains('/'))
        {
            if (relative.Equals("appearance.txt", StringComparison.OrdinalIgnoreCase) ||
                relative.Equals("preferences.json", StringComparison.OrdinalIgnoreCase) ||
                relative.Equals("wallpaper.jpg", StringComparison.OrdinalIgnoreCase) || IsDailyLog(relative)) return true;
            return false;
        }
        if (!relative.StartsWith("AppCatalog/", StringComparison.OrdinalIgnoreCase)) return false;
        var rest = relative["AppCatalog/".Length..];
        if (rest.Length == 0 || rest.Contains('/')) return false;
        var ext = Path.GetExtension(rest);
        return ext.Equals(".json", StringComparison.OrdinalIgnoreCase) || ext.Equals(".png", StringComparison.OrdinalIgnoreCase);
    }
}
