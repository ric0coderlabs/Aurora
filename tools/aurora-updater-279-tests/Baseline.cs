using System.IO.Compression;
internal sealed class Baseline
{
    private int _processQuitTries = 8;
    internal bool Run(string root,string archive,Action<bool> stop)
    {
        try
        {
            using var zip=ZipFile.OpenRead(archive);
            for(int i=0;i<zip.Entries.Count;i++)
            {
                var fileEntry=zip.Entries[i];
                if(Path.EndsInDirectorySeparator(fileEntry.FullName))continue;
                try
                {
                    var filePath = Path.Combine(root, fileEntry.FullName);
                    if (File.Exists(filePath))
                        File.Move(filePath, $"{filePath}.updateremove");
                    Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                    fileEntry.ExtractToFile(filePath, true);
                }
                catch(IOException)
                {
                    if (_processQuitTries-- == 0) throw;
                    stop(fileEntry.FullName.Contains("/AuroraDeviceManager/"));
                    i--;
                }
            }
            zip.Dispose();File.Delete(archive);return true;
        }
        catch(Exception){return false;}
    }
}
