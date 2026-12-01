using System;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using CodeWalker.GameFiles;

internal static class ArchiveStartupCache
{
    private const long FormatVersion = 1;
    private const int CandidateLength = 32;

    // The game must pass CodeWalker's normal installation checks before this call.
    // Return true if this run reused a validated position in the current installation.
    internal static bool Load(string gameRoot, string cacheDirectory)
    {
        if (string.IsNullOrWhiteSpace(cacheDirectory))
        {
            GTA5Keys.LoadFromPath(gameRoot, true);
            return false;
        }

        var executable = new FileInfo(Path.Combine(gameRoot, "GTA5_Enhanced.exe"));
        long length = executable.Length;
        long modified = executable.LastWriteTimeUtc.Ticks;
        string cachePath;
        using (var hash = SHA256.Create())
        {
            byte[] name = hash.ComputeHash(Encoding.UTF8.GetBytes(executable.FullName.ToUpperInvariant()));
            cachePath = Path.Combine(cacheDirectory, BitConverter.ToString(name).Replace("-", "") + ".idx");
        }
        byte[] candidate = null;
        try
        {
            candidate = ReadCandidate(cachePath, executable.FullName, length, modified);
        }
        catch (Exception e) when (IsCacheError(e)) { }
        if (candidate != null)
        {
            try { GTA5Keys.LoadFromPath(gameRoot, true, Convert.ToBase64String(candidate)); }
            finally { Array.Clear(candidate, 0, candidate.Length); }
            return true;
        }

        GTA5Keys.LoadFromPath(gameRoot, true);
        try
        {
            byte[] verified = GTA5Keys.PC_AES_KEY;
            if (verified == null || verified.Length != CandidateLength) return false;
            using (var image = File.OpenRead(executable.FullName))
            {
                executable.Refresh();
                if (length != image.Length || modified != executable.LastWriteTimeUtc.Ticks) return false;
                long position = Locate(image, verified);
                if (position >= 0) Store(cachePath, length, modified, position);
            }
        }
        catch (Exception e) when (IsCacheError(e)) { }
        return false;
    }

    private static byte[] ReadCandidate(string cachePath, string imagePath, long length, long modified)
    {
        using (var hint = new BinaryReader(File.OpenRead(cachePath)))
        {
            if (hint.BaseStream.Length != 4 * sizeof(long) || hint.ReadInt64() != FormatVersion ||
                hint.ReadInt64() != length || hint.ReadInt64() != modified) return null;
            long position = hint.ReadInt64();
            if (position < 0 || position > length - CandidateLength) return null;
            using (var image = new BinaryReader(File.OpenRead(imagePath)))
            {
                image.BaseStream.Position = position;
                byte[] bytes = image.ReadBytes(CandidateLength);
                using (var sha = SHA1.Create())
                    if (bytes.Length == CandidateLength &&
                        sha.ComputeHash(bytes).SequenceEqual(GTA5KeyHashes.PC_AES_KEY_HASH))
                        return bytes;
                Array.Clear(bytes, 0, bytes.Length);
                return null;
            }
        }
    }

    // On a cache miss the original scanner has already authenticated the bytes.
    // A bounded second pass locates them without repeating the expensive hash search.
    private static long Locate(Stream image, byte[] verified)
    {
        var buffer = new byte[128 * 1024];
        int carry = 0;
        int read;
        while ((read = image.Read(buffer, carry, buffer.Length - carry)) != 0)
        {
            int length = carry + read;
            int last = length - verified.Length;
            int i = 0;
            while (i <= last)
            {
                i = Array.IndexOf(buffer, verified[0], i, last - i + 1);
                if (i < 0) break;
                int j = 1;
                while (j < verified.Length && buffer[i + j] == verified[j]) j++;
                if (j == verified.Length) return image.Position - length + i;
                i++;
            }
            carry = Math.Min(length, verified.Length - 1);
            Buffer.BlockCopy(buffer, length - carry, buffer, 0, carry);
        }
        return -1;
    }

    private static void Store(string path, long length, long modified, long position)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var writer = new BinaryWriter(new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
            {
                writer.Write(FormatVersion);
                writer.Write(length);
                writer.Write(modified);
                writer.Write(position);
            }
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        finally { File.Delete(temp); }
    }

    private static bool IsCacheError(Exception e) =>
        e is IOException || e is UnauthorizedAccessException || e is SecurityException;
}
