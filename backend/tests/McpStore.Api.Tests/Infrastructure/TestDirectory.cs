namespace McpStore.Api.Tests.Infrastructure;

/// <summary>Cleanup of temporary test folders, including git repositories.</summary>
public static class TestDirectory
{
    /// <summary>
    /// Deletes a folder recursively, best effort. On Windows git writes its object and pack files read-only, which makes a
    /// plain <see cref="Directory.Delete(string, bool)"/> throw <see cref="UnauthorizedAccessException"/>, and antivirus
    /// scanners can hold a file for a moment: clear the read-only flags and retry a few times before giving up.
    /// </summary>
    public static void Delete(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (!Directory.Exists(path))
                {
                    return;
                }

                foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
                {
                    if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
                    {
                        entry.Attributes &= ~FileAttributes.ReadOnly;
                    }
                }

                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (attempt == 5)
                {
                    return; // best effort: a leftover temp folder must not fail a test
                }

                Thread.Sleep(100 * attempt);
            }
        }
    }
}
