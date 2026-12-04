using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;
using Debug = UnityEngine.Debug;

[DefaultExecutionOrder(-100)]
public class BackendLauncher : MonoBehaviour
{
    [Header("What to look for")]
    [Tooltip("Name of your backend folder")]
    public string folderName = "psychology-chatbot-backend";

    [Tooltip("A file that must exist inside the folder, to confirm it is the right one")]
    public string markerFile = "index.js";

    [Header("Run")]
    public string command = "bun run dev";
    public bool hideWindow = true;

    [Header("Search")]
    [Tooltip("How many folder levels deep the first-run search goes")]
    public int maxSearchDepth = 4;

    private const string PrefKey = "BackendLauncher.Folder";
    private static readonly string[] SkipFolders =
        { "node_modules", ".git", "AppData", "Windows", "Program Files", "Program Files (x86)", "$Recycle.Bin" };

    /// True while the launcher is still finding/starting the backend.
    public static bool IsPreparing { get; private set; }

    private static Process backendProcess;

    private void Awake()
    {
        IsPreparing = true;
    }

    private IEnumerator Start()
    {
        if (backendProcess != null && !backendProcess.HasExited)
        {
            IsPreparing = false;
            yield break;
        }

        // 1. Saved path from a previous run (instant check)
        string folder = PlayerPrefs.GetString(PrefKey, "");
        if (!IsValidBackend(folder))
        {
            folder = null;

            // 2. Likely places next to the project / build (fast)
            folder = FindNearby();

            // 3. Wider search on a background thread (first run only)
            if (folder == null)
            {
                List<string> roots = GetSearchRoots();   // must be read on the main thread
                Debug.Log("Buscando la carpeta del backend (solo la primera vez)...");
                Task<string> search = Task.Run(() => DeepSearch(roots));
                while (!search.IsCompleted) yield return null;
                folder = search.Result;
            }

            if (folder == null)
            {
                Debug.LogError($"No se encontró la carpeta '{folderName}' (con '{markerFile}'). " +
                               "Colócala junto al proyecto/ejecutable o en Documentos/Escritorio.");
                IsPreparing = false;
                yield break;
            }

            PlayerPrefs.SetString(PrefKey, folder);
            PlayerPrefs.Save();
            Debug.Log("Backend encontrado y guardado: " + folder);
        }

        StartBackend(folder);
        IsPreparing = false;
    }

    // ---------- Finding the folder ----------

    private bool IsValidBackend(string path)
    {
        return !string.IsNullOrEmpty(path)
            && Directory.Exists(path)
            && File.Exists(Path.Combine(path, markerFile));
    }

    private string FindNearby()
    {
        string appRoot = Directory.GetParent(Application.dataPath).FullName; // project root (Editor) or exe folder (build)
        string[] bases =
        {
            appRoot,
            Directory.GetParent(appRoot)?.FullName,
            Application.streamingAssetsPath
        };

        foreach (string b in bases)
        {
            if (string.IsNullOrEmpty(b)) continue;
            string candidate = Path.Combine(b, folderName);
            if (IsValidBackend(candidate)) return candidate;
        }
        return null;
    }

    private List<string> GetSearchRoots()
    {
        var roots = new List<string>();
        string appRoot = Directory.GetParent(Application.dataPath).FullName;
        string parent = Directory.GetParent(appRoot)?.FullName;

        if (!string.IsNullOrEmpty(parent)) roots.Add(parent);
        roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        roots.Add(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        return roots;
    }

    private string DeepSearch(List<string> roots)
    {
        foreach (string root in roots)
        {
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;

            // Breadth-first, limited depth
            var queue = new Queue<(string path, int depth)>();
            queue.Enqueue((root, 0));

            while (queue.Count > 0)
            {
                var (path, depth) = queue.Dequeue();

                if (string.Equals(Path.GetFileName(path), folderName, StringComparison.OrdinalIgnoreCase)
                    && IsValidBackend(path))
                    return path;

                if (depth >= maxSearchDepth) continue;

                try
                {
                    foreach (string sub in Directory.GetDirectories(path))
                    {
                        string name = Path.GetFileName(sub);
                        if (Array.IndexOf(SkipFolders, name) >= 0) continue;
                        queue.Enqueue((sub, depth + 1));
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }
        }
        return null;
    }

    // ---------- Running the backend ----------

    private void StartBackend(string folder)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/c {command}",
            WorkingDirectory = folder,
            UseShellExecute = false,
            CreateNoWindow = hideWindow,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        backendProcess = new Process { StartInfo = startInfo };
        backendProcess.OutputDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Debug.Log("[Backend] " + e.Data); };
        backendProcess.ErrorDataReceived += (s, e) => { if (!string.IsNullOrEmpty(e.Data)) Debug.LogWarning("[Backend] " + e.Data); };

        try
        {
            backendProcess.Start();
            backendProcess.BeginOutputReadLine();
            backendProcess.BeginErrorReadLine();
            Debug.Log($"Backend iniciado con '{command}' en {folder}");
        }
        catch (Exception ex)
        {
            Debug.LogError("No se pudo iniciar el backend: " + ex.Message);
        }
    }

    private void OnApplicationQuit()
    {
        StopBackend();
    }

    public static void StopBackend()
    {
        if (backendProcess == null) return;
        try
        {
            if (!backendProcess.HasExited)
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "taskkill",
                    Arguments = $"/PID {backendProcess.Id} /T /F",
                    CreateNoWindow = true,
                    UseShellExecute = false
                })?.WaitForExit(3000);
            }
        }
        catch (Exception ex) { Debug.LogWarning("No se pudo detener el backend: " + ex.Message); }
        finally
        {
            backendProcess.Dispose();
            backendProcess = null;
        }
    }

    [ContextMenu("Forget saved backend folder")]
    private void ForgetSavedFolder()
    {
        PlayerPrefs.DeleteKey(PrefKey);
        Debug.Log("Ruta guardada borrada. Se buscará de nuevo en el próximo inicio.");
    }
}