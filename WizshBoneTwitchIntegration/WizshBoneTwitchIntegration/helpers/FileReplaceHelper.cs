using System;
using System.IO;

namespace WizshBoneTwitchIntegration.Helpers
{
    /// <summary>
    /// The one way a file that must never be left half-written (profile.yaml, the backups file) is replaced.
    /// </summary>
    internal static class FileReplaceHelper
    {
        /// <summary>
        /// Writes the new content next to <paramref name="path"/> first, so a failed write leaves the old file as it
        /// was, then swaps it in (or moves it in when there is no file yet).
        /// <paramref name="beforeSwap"/> runs between the two, once the new content is safely written (e.g. to back up
        /// the old file; it may throw to stop the replace). It returns an undo, run when the swap itself fails: a
        /// backup of a file that was never replaced would push out a real one.
        /// The file written next to it is removed again in every case.
        /// </summary>
        public static void WriteThenSwap(string path, Action<string> write, Func<Action> beforeSwap = null)
        {
            string incomingPath = path + ".incoming";

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                write(incomingPath);

                Action undo = beforeSwap?.Invoke();

                try
                {
                    if (File.Exists(path))
                        File.Replace(incomingPath, path, null);
                    else
                        File.Move(incomingPath, path);
                }
                catch
                {
                    undo?.Invoke();
                    throw;
                }
            }
            finally
            {
                if (File.Exists(incomingPath))
                    File.Delete(incomingPath);
            }
        }
    }
}
