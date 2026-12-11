using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Miffin.AvatarAssembler
{
    /// <summary>
    /// Reads the asset list of a .unitypackage (a gzipped tar with one folder per asset GUID)
    /// without importing it.
    /// </summary>
    public static class UnityPackageReader
    {
        public struct Entry
        {
            public string guid;
            public string assetPath;
        }

        public static List<Entry> ReadAssets(string packagePath)
        {
            var result = new List<Entry>();
            using (var file = new FileStream(packagePath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16))
            using (var gz = new GZipStream(file, CompressionMode.Decompress))
            {
                var header = new byte[512];
                string longName = null;
                while (true)
                {
                    if (!ReadExactly(gz, header, 512)) break;
                    if (IsZeroBlock(header)) break;

                    var name = ReadString(header, 0, 100);
                    var size = ReadOctal(header, 124, 12);
                    var type = (char)header[156];
                    if (ReadString(header, 257, 5) == "ustar")
                    {
                        var prefix = ReadString(header, 345, 155);
                        if (prefix.Length > 0) name = prefix + "/" + name;
                    }
                    if (longName != null) { name = longName; longName = null; }

                    var padded = (size + 511) / 512 * 512;

                    if (type == 'L')
                    {
                        var data = ReadData(gz, size, padded);
                        longName = Encoding.UTF8.GetString(data).TrimEnd('\0');
                        continue;
                    }

                    if (name.StartsWith("./")) name = name.Substring(2);
                    if (name.EndsWith("/pathname", StringComparison.Ordinal) && size < 64 * 1024)
                    {
                        var data = ReadData(gz, size, padded);
                        var text = Encoding.UTF8.GetString(data);
                        var line = text.Split('\n')[0].Trim().TrimEnd('\0');
                        var guid = name.Substring(0, name.IndexOf('/'));
                        result.Add(new Entry { guid = guid, assetPath = line });
                    }
                    else
                    {
                        Skip(gz, padded);
                    }
                }
            }
            return result;
        }

        private static byte[] ReadData(Stream s, long size, long padded)
        {
            var data = new byte[size];
            ReadExactly(s, data, (int)size);
            Skip(s, padded - size);
            return data;
        }

        private static void Skip(Stream s, long count)
        {
            var buffer = new byte[81920];
            while (count > 0)
            {
                var read = s.Read(buffer, 0, (int)Math.Min(buffer.Length, count));
                if (read <= 0) return;
                count -= read;
            }
        }

        private static bool ReadExactly(Stream s, byte[] buffer, int count)
        {
            var offset = 0;
            while (offset < count)
            {
                var read = s.Read(buffer, offset, count - offset);
                if (read <= 0) return false;
                offset += read;
            }
            return true;
        }

        private static bool IsZeroBlock(byte[] block)
        {
            foreach (var b in block)
                if (b != 0) return false;
            return true;
        }

        private static string ReadString(byte[] buffer, int offset, int length)
        {
            var end = offset;
            while (end < offset + length && buffer[end] != 0) end++;
            return Encoding.UTF8.GetString(buffer, offset, end - offset);
        }

        private static long ReadOctal(byte[] buffer, int offset, int length)
        {
            long value = 0;
            for (var i = offset; i < offset + length; i++)
            {
                var c = buffer[i];
                if (c == 0 || c == (byte)' ') { if (value > 0) break; continue; }
                if (c < (byte)'0' || c > (byte)'7') break;
                value = value * 8 + (c - (byte)'0');
            }
            return value;
        }
    }
}
