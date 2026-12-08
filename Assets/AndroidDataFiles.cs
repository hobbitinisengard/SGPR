using System;
using System.IO;
using System.IO.Compression;
using System.Threading.Tasks;
using UnityEngine;

public static class AndroidDataFiles
{
    [Serializable] public class Manifest { public string[] files; }
    // StreamingAssets cannot be enumerated as a filesystem directory inside an APK.
    public static void Install(string destination)
    {
        InstallFiles(destination, ReadManifest(), Application.dataPath);
    }
    public static Task InstallAsync(string destination)
    {
        // Unity APIs stay on the main thread; APK extraction runs on a worker.
        var manifest = ReadManifest();
        string apkPath = Application.dataPath;
        return Task.Run(() => InstallFiles(destination, manifest, apkPath));
    }
    static Manifest ReadManifest()
    {
        var manifestAsset = Resources.Load<TextAsset>("AndroidStreamingFiles");
        if (!manifestAsset) throw new InvalidOperationException("Android StreamingAssets manifest is missing. Use Tools/Android/Prepare project before building.");
        return JsonUtility.FromJson<Manifest>(manifestAsset.text);
    }
    static void InstallFiles(string destination, Manifest manifest, string apkPath)
    {
        Directory.CreateDirectory(destination);
        using (var stream = File.OpenRead(apkPath))
        using (var apk = new ZipArchive(stream, ZipArchiveMode.Read))
            foreach (string relative in manifest.files)
            {
                string target = Path.Combine(destination, relative);
                string extension = Path.GetExtension(relative).ToLowerInvariant();
                if ((extension == ".jpg" || extension == ".json") && File.Exists(target)) continue;
                var entry = apk.GetEntry("assets/" + relative);
                if (entry == null) throw new FileNotFoundException("Missing APK asset: " + relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                using (var input = entry.Open())
                using (var output = File.Create(target)) input.CopyTo(output);
            }
    }
}
