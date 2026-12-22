using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DownloadFolderWatcher.Core
{
    public static class Hashing
    {
        /// <summary>SHA-256 of a file as lower-case hex. The file is only read, never changed or run.</summary>
        public static string Sha256(string path, CancellationToken cancel = default(CancellationToken))
        {
            using (var sha = SHA256.Create())
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20))
            {
                var buffer = new byte[1 << 20];
                int n;
                while ((n = fs.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    sha.TransformBlock(buffer, 0, n, null, 0);
                }
                sha.TransformFinalBlock(buffer, 0, 0);
                var sb = new StringBuilder(64);
                foreach (var b in sha.Hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
