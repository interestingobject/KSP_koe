using System;
using System.Collections.Generic;
using System.IO;
using System.Security;
using System.Threading;
using System.Threading.Tasks;

namespace KoePartResidency
{
    // Warms the OS file cache. Graphics objects are created only by their actual consumers.
    internal sealed class CategoryPrefetch : IDisposable
    {
        readonly string root;
        CancellationTokenSource requested;
        Task worker = Task.CompletedTask;

        internal CategoryPrefetch(string gameData)
        {
            root = Path.GetFullPath(gameData).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        }

        internal Task Request(IEnumerable<string> assets, long budgetBytes)
        {
            string[] files = SafePaths(assets);
            Cancel();
            requested = new CancellationTokenSource();
            var token = requested.Token;
            worker = worker.ContinueWith(_ => Warm(files, budgetBytes, token), CancellationToken.None,
                                         TaskContinuationOptions.None, TaskScheduler.Default);
            return worker;
        }

        string[] SafePaths(IEnumerable<string> assets)
        {
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (string asset in assets)
            {
                if (Path.IsPathRooted(asset))
                    throw new InvalidDataException("Expected a relative asset path: " + asset);
                string full = Path.GetFullPath(Path.Combine(root, asset));
                if (!full.StartsWith(root, StringComparison.Ordinal))
                    throw new InvalidDataException("Asset outside GameData: " + asset);
                paths.Add(full);
            }
            var files = new string[paths.Count];
            paths.CopyTo(files);
            Array.Sort(files, StringComparer.Ordinal);
            return files;
        }

        static void Warm(IEnumerable<string> files, long remaining, CancellationToken cancel)
        {
            var buffer = new byte[64 * 1024];
            foreach (string file in files)
            {
                if (remaining <= 0 || cancel.IsCancellationRequested)
                    return;
                try
                {
                    using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read,
                                                       buffer.Length, FileOptions.SequentialScan))
                    {
                        int read;
                        while (remaining > 0 && !cancel.IsCancellationRequested &&
                               (read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining))) != 0)
                            remaining -= read;
                    }
                }
                catch (IOException) { /* Warmup is optional; the import path handles missing assets. */ }
                catch (UnauthorizedAccessException) { }
                catch (SecurityException) { }
            }
        }

        void Cancel()
        {
            if (requested == null)
                return;
            requested.Cancel();
            requested.Dispose();
            requested = null;
        }

        public void Dispose()
        {
            Cancel();
        }
    }
}
