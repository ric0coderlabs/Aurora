using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace Aurora_Updater;

// No UI or process discovery here. The updater supplies its existing process
// shutdown callbacks; tests use only disposable filesystem fixtures.
internal static class UpdateArchiveExtractor
{
    private const int MaxAttempts = 3;
    private sealed record Entry(ZipArchiveEntry Source, string Relative, string Destination);
    private sealed class Change(string destination, string staged, string backup, byte[] hash)
    {
        internal readonly string Destination = destination, Staged = staged, Backup = backup;
        internal readonly byte[] Hash = hash;
        internal bool OldMoved, NewInstalled;
    }

    internal static bool IsDeviceManagerPath(string relative) =>
        relative.Replace('\\', '/').Split('/').SkipLast(1)
            .Any(part => part.Equals("AuroraDeviceManager", StringComparison.OrdinalIgnoreCase));

    // The archive is only deleted once every file has been installed.
    // On failure restore originals in reverse order, retaining any backup
    // that cannot safely be restored. Never delete unrelated stale backups.
    internal static bool Extract(string root, string archive, string[] ignored,
        Action<bool> requestShutdown, Action<string> beforeInstall,
        Action<string, bool> log, Action<int, int, string> progress, out bool recoveryComplete)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        archive = Path.GetFullPath(archive);
        string staging = Path.Combine(root, ".aurora-update-" + Guid.NewGuid().ToString("N"));
        var changes = new List<Change>();
        recoveryComplete = true;
        bool success = false;
        try
        {
            using (var zip = ZipFile.OpenRead(archive))
            {
                var entries = Plan(root, archive, zip, ignored);
                if (entries.Count == 0) throw new InvalidDataException("Update archive contains no files.");
                Directory.CreateDirectory(staging);
                // Fully decompress before changing any installed file.
                foreach (var entry in entries)
                {
                    string staged = Path.Combine(staging, "new", entry.Relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                    entry.Source.ExtractToFile(staged, false);
                    using var contents = File.OpenRead(staged);
                    changes.Add(new Change(entry.Destination, staged,
                        Path.Combine(staging, "backup", entry.Relative), SHA256.HashData(contents)));
                }
                for (int i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    var change = changes[i];
                    progress(i, entries.Count, entry.Relative);
                    CheckExisting(root, entry.Destination, false);
                    beforeInstall(entry.Relative);
                    CheckExisting(root, entry.Destination, false);
                    Directory.CreateDirectory(Path.GetDirectoryName(entry.Destination)!);
                    Directory.CreateDirectory(Path.GetDirectoryName(change.Backup)!);
                    bool requested = false;
                    void Retry(Action operation)
                    {
                        for (int attempt = 1; ; attempt++)
                        {
                            try { operation(); return; }
                            catch (Exception ex) when (IsRetryable(ex) && attempt < MaxAttempts)
                            {
                                log($"{entry.Relative} is inaccessible (attempt {attempt}/{MaxAttempts}): {ex.Message}", false);
                                if (!requested)
                                {
                                    requested = true;
                                    requestShutdown(IsDeviceManagerPath(entry.Relative));
                                }
                                Thread.Sleep(250);
                            }
                        }
                    }
                    if (File.Exists(entry.Destination))
                    {
                        Retry(() =>
                        {
                            CheckExisting(root, entry.Destination, false);
                            File.Move(entry.Destination, change.Backup);
                        });
                        change.OldMoved = true;
                    }
                    Retry(() =>
                    {
                        CheckExisting(root, entry.Destination, false);
                        File.Move(change.Staged, entry.Destination);
                    });
                    change.NewInstalled = true;
                }
            }
            success = true;
        }
        catch (Exception ex)
        {
            log("Update extraction failed: " + ex.Message, true);
            foreach (var change in changes.AsEnumerable().Reverse())
            {
                if (!change.NewInstalled && !change.OldMoved) continue;
                try
                {
                    // Do not follow a changed parent or delete a
                    // destination changed by another writer.
                    CheckExisting(root, change.Destination, false);
                    if (change.NewInstalled)
                    {
                        using (var current = File.OpenRead(change.Destination))
                            if (!SHA256.HashData(current).SequenceEqual(change.Hash))
                                throw new IOException("Destination changed since installation.");
                        File.Delete(change.Destination);
                    }
                    if (change.OldMoved) File.Move(change.Backup, change.Destination);
                }
                catch (Exception rollbackError)
                {
                    recoveryComplete = false;
                    log($"Could not restore {change.Destination}. Preserve recovery files in {staging}: {rollbackError.Message}", true);
                }
            }
            log(recoveryComplete ? "Installed files restored; update archive retained."
                : $"Rollback incomplete. Do not restart Aurora. Preserve {archive} and {staging} for recovery.", true);
        }
        finally
        {
            if (success || recoveryComplete)
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
                catch (Exception ex) { log($"Could not remove update staging directory {staging}: {ex.Message}", false); }
            }
        }
        if (success)
        {
            try { File.Delete(archive); }
            catch (Exception ex) { log($"Files installed; could not remove {archive}: {ex.Message}", false); }
        }
        return success;
    }

    private static bool IsRetryable(Exception ex) =>
        (ex is IOException || ex is UnauthorizedAccessException) && (ex.HResult & 0xffff) is 5 or 32 or 33;

    private static List<Entry> Plan(string root, string archive, ZipArchive zip, string[] ignored)
    {
        var entries = new List<Entry>();
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string prefix = Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar;
        foreach (var entry in zip.Entries)
        {
            string name = entry.FullName.Replace('\\', '/');
            bool directory = name.EndsWith('/');
            string[] parts = (directory ? name[..^1] : name).Split('/');
            if (parts.Any(InvalidPart)) throw new InvalidDataException("Invalid update entry: " + entry.FullName);
            string relative = Path.Combine(parts);
            string target = Path.GetFullPath(Path.Combine(root, relative));
            if (!target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                target.Equals(archive, StringComparison.OrdinalIgnoreCase) ||
                relative.EndsWith(".updateremove", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Invalid update destination: " + entry.FullName);

            if (directory)
            {
                // Preserve upstream's directory-entry skip; validate the
                // destination and conflicts without extracting directory data.
                directories.Add(target);
                continue;
            }
            if (ignored.Contains(entry.FullName)) continue;
            if (!files.Add(target)) throw new InvalidDataException("Duplicate update destination: " + entry.FullName);
            for (string? parent = Path.GetDirectoryName(target);
                parent != null && !parent.Equals(root, StringComparison.OrdinalIgnoreCase);
                parent = Path.GetDirectoryName(parent))
                directories.Add(parent);
            entries.Add(new Entry(entry, relative, target));
        }
        if (files.Overlaps(directories)) throw new InvalidDataException("Archive contains a file/directory collision.");
        foreach (var entry in entries) CheckExisting(root, entry.Destination, false);
        return entries;
    }

    private static bool InvalidPart(string part)
    {
        if (part.Length == 0 || part is "." or ".." || part.EndsWith(' ') || part.EndsWith('.') ||
            part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.Contains(':')) return true;
        // Windows device aliases are not files, even with an extension.
        string stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
                "123456789¹²³".Contains(stem[3]));
    }

    private static void CheckExisting(string root, string destination, bool directory)
    {
        string relative = Path.GetRelativePath(root, destination);
        string current = root;
        string[] parts = relative.Split(Path.DirectorySeparatorChar);
        for (int i = -1; i < parts.Length; i++)
        {
            if (i >= 0) current = Path.Combine(current, parts[i]);
            FileAttributes attributes;
            try { attributes = File.GetAttributes(current); }
            catch (FileNotFoundException) { continue; }
            catch (DirectoryNotFoundException) { continue; }
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Reparse-point update destination: " + current);
            bool expectedDirectory = i < parts.Length - 1 || directory;
            if (((attributes & FileAttributes.Directory) != 0) != expectedDirectory)
                throw new IOException("File/directory collision: " + current);
        }
    }
}
