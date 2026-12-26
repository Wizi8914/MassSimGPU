using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using Unity.Profiling;
using UnityEngine;

public class BenchmarkRunner : MonoBehaviour
{
    public enum SaveLocation
    {
        AssetsFolder,
        AbsolutePath
    }

    [Header("References")]
    [SerializeField] private CrowdManager crowdManager;
    [SerializeField] private CameraController cameraController;

    [Header("Output Settings")]
    [SerializeField] private SaveLocation saveLocation = SaveLocation.AssetsFolder;
    [SerializeField] private string assetsSubFolder = "Benchmarks";
    [SerializeField] private string absolutePath = @"C:\Benchmarks";

    [Header("Benchmark Configuration")]
    [SerializeField] private int randomSeed = 42;
    [SerializeField] private int warmupFrames = 60;
    [SerializeField] private int sampleFrames = 200;
    [SerializeField] private int[] agentTiers = new int[]
    {
        10_000,
        50_000,
        100_000,
        250_000,
        500_000,
        1_000_000,
        2_000_000
    };

    private ProfilerRecorder _mainThreadRecorder;
    private ProfilerRecorder _gpuWaitRecorder;

    // Larger buffer (16) prevents 0.000 GPU timings when GPU falls several frames behind at 1M-2M+ agents
    private readonly FrameTiming[] _frameTimings = new FrameTiming[16];
    private ulong _lastResolvedGpuTimestamp;
    private bool _isRunning;

    public bool IsRunning => _isRunning;
    public event Action<string> OnStatusChanged;
    public event Action OnBenchmarkFinished;

    private void OnEnable()
    {
        _mainThreadRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 1);
        _gpuWaitRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Gfx.WaitForPresentOnGfxThread", 1);
    }

    private void OnDisable()
    {
        _mainThreadRecorder.Dispose();
        _gpuWaitRecorder.Dispose();
        _isRunning = false;
    }

    [ContextMenu("Run Benchmark")]
    public void StartBenchmark()
    {
        if (_isRunning || crowdManager == null || agentTiers == null || agentTiers.Length == 0) return;

        cameraController.ResetCameraPosition();
        cameraController.canMove = false;

        StartCoroutine(RunBenchmarkRoutine());
    }

    [ContextMenu("Open Output Folder")]
    public void OpenOutputFolder()
    {
        string folder = GetOutputFolder();
        Directory.CreateDirectory(folder);
        Application.OpenURL("file:///" + folder.Replace("\\", "/"));
    }

    private IEnumerator RunBenchmarkRoutine()
    {
        _isRunning = true;
        int initialAgentCount = crowdManager.agentCount;
        int safeSampleFrames = Mathf.Max(sampleFrames, 1);
        bool completed = false;
        string csvContent = null;

        try
        {
            const string sep = ";";
            CultureInfo culture = CultureInfo.GetCultureInfo("fr-FR");

            var csv = new StringBuilder();

            // Table headers on row 1
            csv.AppendLine(string.Join(sep, new[]
            {
                "Agents",
                "Avg Frame (ms)",
                "Min Frame (ms)",
                "Max Frame (ms)",
                "Avg FPS",
                "Real CPU (ms)",
                "GPU Wait (ms)",
                "Avg GPU (ms)",
                "Throughput (Agents/ms)",
                "VRAM Buffers (MB)"
            }));

            for (int t = 0; t < agentTiers.Length; t++)
            {
                int count = agentTiers[t];
                OnStatusChanged?.Invoke($"Bench {t + 1}/{agentTiers.Length} ({count:N0})");

                crowdManager.ClearSimulation();
                yield return null;

                UnityEngine.Random.InitState(randomSeed);
                crowdManager.agentCount = count;
                crowdManager.StartAgents();
                _lastResolvedGpuTimestamp = 0;

                // Warm-up phase
                for (int w = 0; w < warmupFrames; w++)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    yield return null;
                }

                // Sampling phase
                double sumFrameMs = 0;
                double minFrameMs = double.MaxValue;
                double maxFrameMs = double.MinValue;

                double sumRealCpuMs = 0;
                double sumGpuWaitMs = 0;
                int cpuSamples = 0;

                double sumGpuMs = 0;
                int gpuSamples = 0;

                for (int s = 0; s < safeSampleFrames; s++)
                {
                    yield return null;

                    double frameMs = Time.unscaledDeltaTime * 1000.0;
                    sumFrameMs += frameMs;
                    if (frameMs < minFrameMs) minFrameMs = frameMs;
                    if (frameMs > maxFrameMs) maxFrameMs = frameMs;

                    if (_mainThreadRecorder.Valid && _mainThreadRecorder.LastValue > 0)
                    {
                        double totalMainMs = _mainThreadRecorder.LastValue * 1e-6;
                        double waitMs = (_gpuWaitRecorder.Valid && _gpuWaitRecorder.LastValue > 0)
                            ? _gpuWaitRecorder.LastValue * 1e-6
                            : 0.0;

                        sumGpuWaitMs += waitMs;
                        sumRealCpuMs += Math.Max(0.0, totalMainMs - waitMs);
                        cpuSamples++;
                    }

                    FrameTimingManager.CaptureFrameTimings();
                    uint timingCount = FrameTimingManager.GetLatestTimings((uint)_frameTimings.Length, _frameTimings);
                    for (int i = 0; i < timingCount; i++)
                    {
                        if (_frameTimings[i].gpuFrameTime > 0 &&
                            _frameTimings[i].frameStartTimestamp > _lastResolvedGpuTimestamp)
                        {
                            _lastResolvedGpuTimestamp = _frameTimings[i].frameStartTimestamp;
                            sumGpuMs += _frameTimings[i].gpuFrameTime;
                            gpuSamples++;
                            break;
                        }
                    }
                }

                double avgFrameMs = sumFrameMs / safeSampleFrames;
                double avgFps = 1000.0 / Math.Max(avgFrameMs, 0.001);
                double avgRealCpuMs = cpuSamples > 0 ? sumRealCpuMs / cpuSamples : 0;
                double avgGpuWaitMs = cpuSamples > 0 ? sumGpuWaitMs / cpuSamples : 0;
                double avgGpuMs = gpuSamples > 0 ? sumGpuMs / gpuSamples : -1;
                double agentsPerMs = count / Math.Max(avgFrameMs, 0.001);
                float buffersMB = crowdManager.GetAllocatedBufferMemoryMB();

                string gpuMsStr = avgGpuMs >= 0 ? avgGpuMs.ToString("F3", culture) : "N/A";

                csv.AppendLine(string.Join(sep, new[]
                {
                    count.ToString(culture),
                    avgFrameMs.ToString("F3", culture),
                    minFrameMs.ToString("F3", culture),
                    maxFrameMs.ToString("F3", culture),
                    avgFps.ToString("F2", culture),
                    avgRealCpuMs.ToString("F3", culture),
                    avgGpuWaitMs.ToString("F3", culture),
                    gpuMsStr,
                    agentsPerMs.ToString("F0", culture),
                    buffersMB.ToString("F2", culture)
                }));
            }

            string gpuName = SystemInfo.graphicsDeviceName.Replace(";", " ").Trim();
            string cpuName = SystemInfo.processorType.Replace(";", " ").Trim();


            // Add system and benchmark info to the CSV
            csv.AppendLine();
            csv.AppendLine($"System & Benchmark Info{sep}");
            csv.AppendLine($"Date{sep}{DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            csv.AppendLine($"GPU{sep}{gpuName} ({SystemInfo.graphicsMemorySize} MB VRAM)");
            csv.AppendLine($"CPU{sep}{cpuName} ({SystemInfo.processorCount} threads)");
            csv.AppendLine($"Graphics API{sep}{SystemInfo.graphicsDeviceType}");
            csv.AppendLine($"Random Seed{sep}{randomSeed}");
            csv.AppendLine($"Warmup / Sample Frames{sep}{warmupFrames} / {safeSampleFrames}");

            csvContent = csv.ToString();
            completed = true;
        }
        finally
        {
            if (crowdManager != null)
            {
                crowdManager.ClearSimulation();
                crowdManager.agentCount = initialAgentCount;
            }

            _isRunning = false;
            Debug.Log($"[Benchmark] Finished");
            OnBenchmarkFinished?.Invoke();
        }

        if (completed && !string.IsNullOrEmpty(csvContent))
        {
            cameraController.canMove = true;

            string fileName = SaveCsv(csvContent);
            Debug.Log($"[Benchmark] Saved: {fileName}");
        }
    }

    private string GetOutputFolder()
    {
        switch (saveLocation)
        {
            case SaveLocation.AbsolutePath:
                return string.IsNullOrWhiteSpace(absolutePath)
                    ? Application.dataPath
                    : absolutePath.Trim();

            case SaveLocation.AssetsFolder:
            default:
                return string.IsNullOrWhiteSpace(assetsSubFolder)
                    ? Application.dataPath
                    : Path.Combine(Application.dataPath, assetsSubFolder.Trim());
        }
    }

    private string SaveCsv(string content)
    {
        string folder = GetOutputFolder();
        Directory.CreateDirectory(folder);

        string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
        string fileName = $"Benchmark_{timestamp}.csv";
        string fullPath = Path.Combine(folder, fileName);

        // UTF-8 with BOM ensures Excel opens accents and separators properly on double-click
        File.WriteAllText(fullPath, content, new UTF8Encoding(true));

    #if UNITY_EDITOR
        if (saveLocation == SaveLocation.AssetsFolder)
            UnityEditor.AssetDatabase.Refresh();
    #endif

        return fileName;
    }
}
