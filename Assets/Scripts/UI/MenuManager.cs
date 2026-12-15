using UnityEngine;
using UnityEngine.UIElements;
using Unity.Profiling;
using UnityEngine.Profiling;

[RequireComponent(typeof(PanelRenderer))]
public class MenuManager : MonoBehaviour
{
    private enum SimMode
    {
        NoSimulation,
        Running,
        Paused
    }

    [SerializeField] private CrowdManager crowdManager;
    [SerializeField] private BenchmarkRunner benchmarkRunner;
    [SerializeField] private float uiRefreshInterval = 0.25f;

    private PanelRenderer _panelRenderer;
    private VisualElement _root;

    // Simulation UI
    private Label _statusLabel;
    private Label _agentCountLabel;
    private Label _threadGroupLabel;
    private Label _kernelSizeLabel;
    private Label _fpsLabel;

    // CPU UI
    private Label _cpuModelLabel;
    private Label _cpuSpecsLabel;
    private Label _cpuUsageLabel;
    private Label _systemMemoryLabel;

    // GPU UI
    private Label _gpuNameLabel;
    private Label _gpuApiLabel;
    private Label _gpuUsageLabel;
    private Label _gpuMemoryLabel;

    // Controls UI
    private Button _startButton;
    private Button _clearButton;
    private Button _pauseButton;
    private Button _benchmarkButton;
    private SliderInt _agentCountSlider;

    // Performance metrics
    private ProfilerRecorder _mainThreadRecorder;
    private readonly FrameTiming[] _frameTimings = new FrameTiming[4];
    private double _accumulatedGpuMs;
    private int _gpuSampleCount;

    private float _timer;
    private int _frameCount;
    private float _accumulatedDeltaTime;

    private void Awake()
    {
        _panelRenderer = GetComponent<PanelRenderer>();
    }

    private void OnEnable()
    {
        _mainThreadRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 15);

        if (_panelRenderer != null)
            _panelRenderer.RegisterUIReloadCallback(OnUIReload);
    }

    private void OnDisable()
    {
        _mainThreadRecorder.Dispose();
    }

    private void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        _root = root;

        _statusLabel = _root.Q<Label>("StatusLabel");
        _agentCountLabel = _root.Q<Label>("AgentCountLabel");
        _threadGroupLabel = _root.Q<Label>("ThreadGroupLabel");
        _kernelSizeLabel = _root.Q<Label>("KernelThreadGroupSizeLabel");
        _fpsLabel = _root.Q<Label>("FPSLabel");

        _cpuModelLabel = _root.Q<Label>("CpuModelLabel");
        _cpuSpecsLabel = _root.Q<Label>("CpuSpecsLabel");
        _cpuUsageLabel = _root.Q<Label>("CpuUsageLabel");
        _systemMemoryLabel = _root.Q<Label>("SystemMemoryLabel");

        _gpuNameLabel = _root.Q<Label>("GpuNameLabel");
        _gpuApiLabel = _root.Q<Label>("GpuApiLabel");
        _gpuUsageLabel = _root.Q<Label>("GpuUsageLabel");
        _gpuMemoryLabel = _root.Q<Label>("GpuMemoryLabel");

        _startButton = _root.Q<Button>("StartButton");
        _clearButton = _root.Q<Button>("ClearButton");
        _pauseButton = _root.Q<Button>("PlayPauseButton");
        _agentCountSlider = _root.Q<SliderInt>("AgentCountSlider");

        if (_cpuModelLabel != null)
            _cpuModelLabel.text = SystemInfo.processorType;

        if (_cpuSpecsLabel != null)
            _cpuSpecsLabel.text = $"{SystemInfo.processorCount} threads @ {SystemInfo.processorFrequency} MHz";

        if (_gpuNameLabel != null)
            _gpuNameLabel.text = SystemInfo.graphicsDeviceName;

        if (_gpuApiLabel != null)
            _gpuApiLabel.text = $"{SystemInfo.graphicsDeviceType} | SM {SystemInfo.graphicsShaderLevel / 10f:F1} | Compute: {SystemInfo.supportsComputeShaders}";

        if (_startButton != null)
        {
            _startButton.clicked += () =>
            {
                crowdManager.StartAgents();
                UpdateUI();
                UpdateMemoryUI();
            };
        }

        if (_clearButton != null)
        {
            _clearButton.clicked += () =>
            {
                crowdManager.ClearSimulation();
                UpdateUI();
                UpdateMemoryUI();
            };
        }

        if (_pauseButton != null)
        {
            _pauseButton.clicked += () =>
            {
                if (crowdManager.IsPaused())
                    crowdManager.ResumeSimulation();
                else
                    crowdManager.PauseSimulation();

                UpdateUI();
            };
        }

        _benchmarkButton = _root.Q<Button>("BenchmarkButton");

        if (_benchmarkButton != null && benchmarkRunner != null)
        {
            _benchmarkButton.clicked += () =>
            {
                Debug.Log("Starting benchmark...");
                benchmarkRunner.StartBenchmark();
                UpdateUI();
            };

            // Display benchmark progress in StatusLabel and refresh UI when done
            benchmarkRunner.OnStatusChanged += status =>
            {
                if (_statusLabel != null)
                {
                    _statusLabel.text = status;
                    _statusLabel.style.color = Color.cyan;
                }
                UpdateUI();
            };
        }

        var colorModeDropdown = _root.Q<EnumField>("ColorModeDropdown");
        if (colorModeDropdown != null)
        {
            colorModeDropdown.Init(crowdManager.curentColorMode);
            colorModeDropdown.RegisterValueChangedCallback(evt =>
            {
                crowdManager.curentColorMode = (CrowdManager.AgentColorMode)evt.newValue;
                crowdManager.UpdateAgentMaterial();
                UpdateUI();
            });
        }

        if (_agentCountSlider != null)
        {
            _agentCountSlider.value = crowdManager.agentCount;
            _agentCountSlider.RegisterValueChangedCallback(evt =>
            {
                crowdManager.agentCount = evt.newValue;
                UpdateUI();
            });
        }

        UpdateUI();
        UpdateMemoryUI();
    }

    private void UpdateUI()
    {
        if (_root == null || crowdManager == null) return;

        if (_agentCountLabel != null)
            _agentCountLabel.text = crowdManager.getSimulatedAgentCount().ToString("N0");

        if (_threadGroupLabel != null)
            _threadGroupLabel.text = crowdManager.GetThreadGroup().ToString("N0");

        if (_kernelSizeLabel != null)
        {
            var kernelSize = crowdManager.getKernelThreadGroupSize();
            _kernelSizeLabel.text = $"x: {kernelSize.x}, y: {kernelSize.y}, z: {kernelSize.z}";
        }

        bool isRunning = crowdManager.IsSimulationRunning();
        bool isPaused = crowdManager.IsPaused();
        bool isBenchmarking = benchmarkRunner != null && benchmarkRunner.IsRunning;

        _startButton?.SetEnabled(!isRunning && !isBenchmarking);
        _clearButton?.SetEnabled(isRunning && !isBenchmarking);
        _pauseButton?.SetEnabled(isRunning && !isBenchmarking);
        _agentCountSlider?.SetEnabled(!isRunning && !isBenchmarking);
        _benchmarkButton?.SetEnabled(!isRunning && !isBenchmarking);

        if (isBenchmarking) return;

        if (!isRunning)
        {
            if (_pauseButton != null) _pauseButton.text = "▶︎";
            SetStatusLabel(SimMode.NoSimulation);
        }
        else if (isPaused)
        {
            if (_pauseButton != null) _pauseButton.text = "▶︎";
            SetStatusLabel(SimMode.Paused);
        }
        else
        {
            if (_pauseButton != null) _pauseButton.text = "❚❚";
            SetStatusLabel(SimMode.Running);
        }
    }

    private void Update()
    {
        if (_root == null) return;

        FrameTimingManager.CaptureFrameTimings();
        uint count = FrameTimingManager.GetLatestTimings((uint)_frameTimings.Length, _frameTimings);
        for (int i = 0; i < count; i++)
        {
            if (_frameTimings[i].gpuFrameTime > 0)
            {
                _accumulatedGpuMs += _frameTimings[i].gpuFrameTime;
                _gpuSampleCount++;
                break; // Take the most recent resolved GPU frame
            }
        }

        _accumulatedDeltaTime += Time.unscaledDeltaTime;
        _frameCount++;
        _timer += Time.unscaledDeltaTime;

        if (_timer >= uiRefreshInterval)
        {
            UpdateRealTimeUI();
            _timer = 0f;
            _accumulatedDeltaTime = 0f;
            _frameCount = 0;
            _accumulatedGpuMs = 0;
            _gpuSampleCount = 0;
        }
    }

    private void UpdateRealTimeUI()
    {
        // FPS & Frame Time
        float avgDeltaMs = (_accumulatedDeltaTime / _frameCount) * 1000f;
        float fps = 1000f / Mathf.Max(avgDeltaMs, 0.001f);
        if (_fpsLabel != null)
            _fpsLabel.text = $"{fps:F1} FPS ({avgDeltaMs:F2} ms)";

        // Real-time CPU
        if (_cpuUsageLabel != null)
        {
            double cpuMs = GetRecorderAverageMs(_mainThreadRecorder);
            _cpuUsageLabel.text = $"{cpuMs:F2} ms";
        }

        // Real-time GPU
        if (_gpuUsageLabel != null)
        {
            if (_gpuSampleCount > 0)
            {
                double avgGpuMs = _accumulatedGpuMs / _gpuSampleCount;
                _gpuUsageLabel.text = $"{avgGpuMs:F2} ms";
            }
            else
            {
                _gpuUsageLabel.text = "Waiting GPU...";
            }
        }

        UpdateMemoryUI();
    }

    private void UpdateMemoryUI()
    {
        if (_systemMemoryLabel != null)
        {
            float managedRamMB = Profiler.GetMonoUsedSizeLong() / (1024f * 1024f);
            _systemMemoryLabel.text = $"{managedRamMB:F1} MB / {SystemInfo.systemMemorySize} MB";
        }

        if (_gpuMemoryLabel != null && crowdManager != null)
        {
            float buffersMB = crowdManager.GetAllocatedBufferMemoryMB();
            _gpuMemoryLabel.text = $"{buffersMB:F2} MB (Buffers) / {SystemInfo.graphicsMemorySize} MB";
        }
    }

    private static double GetRecorderAverageMs(ProfilerRecorder recorder)
    {
        int count = recorder.Count;
        if (count == 0) return 0;

        double sum = 0;
        for (int i = 0; i < count; i++)
            sum += recorder.GetSample(i).Value;

        return (sum / count) * 1e-6;
    }

    private void SetStatusLabel(SimMode mode)
    {
        if (_statusLabel == null) return;

        switch (mode)
        {
            case SimMode.NoSimulation:
                _statusLabel.text = "No simulation";
                _statusLabel.style.color = Color.red;
                break;
            case SimMode.Running:
                _statusLabel.text = "Simulation running";
                _statusLabel.style.color = Color.green;
                break;
            case SimMode.Paused:
                _statusLabel.text = "Simulation paused";
                _statusLabel.style.color = Color.yellow;
                break;
        }
    }
}