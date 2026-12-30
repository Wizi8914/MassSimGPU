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

    private PanelRenderer m_panelRenderer;
    private VisualElement m_root;

    // Simulation UI
    private Label m_statusLabel;
    private Label m_agentCountLabel;
    private Label m_threadGroupLabel;
    private Label m_kernelSizeLabel;
    private Label m_fpsLabel;

    // CPU UI
    private Label m_cpuModelLabel;
    private Label m_cpuSpecsLabel;
    private Label m_cpuUsageLabel;
    private Label m_systemMemoryLabel;

    // GPU UI
    private Label m_gpuNameLabel;
    private Label m_gpuApiLabel;
    private Label m_gpuUsageLabel;
    private Label m_gpuMemoryLabel;

    // Controls UI
    private Button m_startButton;
    private Button m_clearButton;
    private Button m_pauseButton;
    private Button m_benchmarkButton;
    private SliderInt m_agentCountSlider;

    // Performance metrics
    private ProfilerRecorder m_mainThreadRecorder;
    private readonly FrameTiming[] m_frameTimings = new FrameTiming[16];
    private double m_accumulatedGpuMs;
    private int m_gpuSampleCount;

    private float m_timer;
    private int m_frameCount;
    private float m_accumulatedDeltaTime;

    // Tracked state to keep controls synchronized even if an event is missed
    private bool m_wasRunning;
    private bool m_wasPaused;
    private bool m_wasBenchmarking;

    private void Awake()
    {
        m_panelRenderer = GetComponent<PanelRenderer>();
    }

    private void OnEnable()
    {
        m_mainThreadRecorder = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 15);

        if (m_panelRenderer != null)
            m_panelRenderer.RegisterUIReloadCallback(OnUIReload);

        if (benchmarkRunner != null)
        {
            benchmarkRunner.OnStatusChanged += HandleBenchmarkStatusChanged;
            benchmarkRunner.OnBenchmarkFinished += HandleBenchmarkFinished;
        }
    }

    private void OnDisable()
    {
        m_mainThreadRecorder.Dispose();

        if (benchmarkRunner != null)
        {
            benchmarkRunner.OnStatusChanged -= HandleBenchmarkStatusChanged;
            benchmarkRunner.OnBenchmarkFinished -= HandleBenchmarkFinished;
        }
    }

    private void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        m_root = root;

        // Sim UI elements
        m_statusLabel = m_root.Q<Label>("StatusLabel");
        m_agentCountLabel = m_root.Q<Label>("AgentCountLabel");
        m_threadGroupLabel = m_root.Q<Label>("ThreadGroupLabel");
        m_kernelSizeLabel = m_root.Q<Label>("KernelThreadGroupSizeLabel");
        m_fpsLabel = m_root.Q<Label>("FPSLabel");

        // CPU UI elements
        m_cpuModelLabel = m_root.Q<Label>("CpuModelLabel");
        m_cpuSpecsLabel = m_root.Q<Label>("CpuSpecsLabel");
        m_cpuUsageLabel = m_root.Q<Label>("CpuUsageLabel");
        m_systemMemoryLabel = m_root.Q<Label>("SystemMemoryLabel");

        // GPU UI elements
        m_gpuNameLabel = m_root.Q<Label>("GpuNameLabel");
        m_gpuApiLabel = m_root.Q<Label>("GpuApiLabel");
        m_gpuUsageLabel = m_root.Q<Label>("GpuUsageLabel");
        m_gpuMemoryLabel = m_root.Q<Label>("GpuMemoryLabel");

        // control elements
        m_startButton = m_root.Q<Button>("StartButton");
        m_clearButton = m_root.Q<Button>("ClearButton");
        m_pauseButton = m_root.Q<Button>("PlayPauseButton");
        m_benchmarkButton = m_root.Q<Button>("BenchmarkButton");
        m_agentCountSlider = m_root.Q<SliderInt>("AgentCountSlider");


        // Static hardware info
        if (m_cpuModelLabel != null)
            m_cpuModelLabel.text = SystemInfo.processorType;

        if (m_cpuSpecsLabel != null)
            m_cpuSpecsLabel.text = $"{SystemInfo.processorCount} threads @ {SystemInfo.processorFrequency} MHz";

        if (m_gpuNameLabel != null)
            m_gpuNameLabel.text = SystemInfo.graphicsDeviceName;

        if (m_gpuApiLabel != null)
            m_gpuApiLabel.text = $"{SystemInfo.graphicsDeviceType} | SM {SystemInfo.graphicsShaderLevel / 10f:F1} | Compute: {SystemInfo.supportsComputeShaders}";

        //Control callbacks
        if (m_startButton != null)
        {
            m_startButton.clicked += () =>
            {
                if (crowdManager == null) return;
                crowdManager.StartAgents();
                UpdateUI();
                UpdateMemoryUI();
            };
        }

        if (m_clearButton != null)
        {
            m_clearButton.clicked += () =>
            {
                if (crowdManager == null) return;
                crowdManager.ClearSimulation();
                UpdateUI();
                UpdateMemoryUI();
            };
        }

        if (m_pauseButton != null)
        {
            m_pauseButton.clicked += () =>
            {
                if (crowdManager == null) return;
                if (crowdManager.IsPaused())
                    crowdManager.ResumeSimulation();
                else
                    crowdManager.PauseSimulation();

                UpdateUI();
            };
        }

        if (m_benchmarkButton != null && benchmarkRunner != null)
        {
            m_benchmarkButton.clicked += () =>
            {
                benchmarkRunner.StartBenchmark();
                UpdateUI();
            };
        }

        var showGridToggle = m_root.Q<Toggle>("ShowGridToggle");
        if (showGridToggle != null && crowdManager != null)
        {
            showGridToggle.SetValueWithoutNotify(crowdManager.ShowGrid);
            showGridToggle.RegisterValueChangedCallback(evt => crowdManager.SetShowGrid(evt.newValue));
        }

        var lineWidthSlider = m_root.Q<Slider>("LineWidthSlider");
        if (lineWidthSlider != null && crowdManager != null)
        {
            lineWidthSlider.SetValueWithoutNotify(crowdManager.GridLineWidth);
            lineWidthSlider.RegisterValueChangedCallback(evt => crowdManager.GridLineWidth = evt.newValue);
        }

        var cellSizeSlider = m_root.Q<Slider>("CellSizeSlider");
        if (cellSizeSlider != null && crowdManager != null)
        {
            cellSizeSlider.SetValueWithoutNotify(crowdManager.CellSize);
            cellSizeSlider.RegisterValueChangedCallback(evt =>
            {
                crowdManager.SetCellSize(evt.newValue);
                UpdateMemoryUI();
            });
        }

        var colorModeDropdown = m_root.Q<EnumField>("ColorModeDropdown");
        if (colorModeDropdown != null && crowdManager != null)
        {
            colorModeDropdown.Init(crowdManager.curentColorMode);
            colorModeDropdown.RegisterValueChangedCallback(evt =>
            {
                crowdManager.curentColorMode = (CrowdManager.AgentColorMode)evt.newValue;
                crowdManager.UpdateAgentMaterial();
                UpdateUI();
            });
        }

        var meshTypeDropdown = m_root.Q<EnumField>("MeshTypeDropdown");
        if (meshTypeDropdown != null && crowdManager != null)
        {
            meshTypeDropdown.Init(crowdManager.meshType);
            meshTypeDropdown.RegisterValueChangedCallback(evt =>
            {
                crowdManager.meshType = (CrowdManager.MeshType)evt.newValue;

                Debug.Log($"MeshType changed to: {crowdManager.meshType}");
                crowdManager.UpdateAgentMesh();
                UpdateUI();
            });
        }

        var followMouseToggle = m_root.Q<Toggle>("FollowMouseToggle");
        if (followMouseToggle != null && crowdManager != null)
        {
            followMouseToggle.value = crowdManager.followMouse;
            followMouseToggle.RegisterValueChangedCallback(evt =>
            {
                crowdManager.followMouse = evt.newValue;
                UpdateUI();
            });
        }

        var attractionStrengthSlider = m_root.Q<Slider>("AttractionStrengthSlider");
        if (attractionStrengthSlider != null && crowdManager != null)
        {
            attractionStrengthSlider.value = crowdManager.attractionStrength;
            attractionStrengthSlider.RegisterValueChangedCallback(evt =>
            {
                crowdManager.attractionStrength = evt.newValue;
                UpdateUI();
            });
        }

        if (m_agentCountSlider != null && crowdManager != null)
        {
            m_agentCountSlider.value = crowdManager.agentCount;
            m_agentCountSlider.RegisterValueChangedCallback(evt =>
            {
                crowdManager.agentCount = evt.newValue;
                UpdateUI();
            });
        }

        UpdateUI();
        UpdateMemoryUI();
    }

    private void HandleBenchmarkStatusChanged(string status)
    {
        if (m_statusLabel != null)
        {
            m_statusLabel.text = status;
            m_statusLabel.style.color = Color.cyan;
        }
        UpdateUI();
    }

    private void HandleBenchmarkFinished()
    {
        if (m_agentCountSlider != null && crowdManager != null)
            m_agentCountSlider.SetValueWithoutNotify(crowdManager.agentCount);

        UpdateUI();
        UpdateMemoryUI();
    }

    private void UpdateUI()
    {
        if (m_root == null || crowdManager == null) return;

        if (m_agentCountLabel != null)
            m_agentCountLabel.text = crowdManager.getSimulatedAgentCount().ToString("N0");

        if (m_threadGroupLabel != null)
            m_threadGroupLabel.text = crowdManager.GetThreadGroup().ToString("N0");

        if (m_kernelSizeLabel != null)
        {
            var kernelSize = crowdManager.getKernelThreadGroupSize();
            m_kernelSizeLabel.text = $"x: {kernelSize.x}, y: {kernelSize.y}, z: {kernelSize.z}";
        }

        bool isRunning = crowdManager.IsSimulationRunning();
        bool isPaused = crowdManager.IsPaused();
        bool isBenchmarking = benchmarkRunner != null && benchmarkRunner.IsRunning;

        m_wasRunning = isRunning;
        m_wasPaused = isPaused;
        m_wasBenchmarking = isBenchmarking;

        m_startButton?.SetEnabled(!isRunning && !isBenchmarking);
        m_clearButton?.SetEnabled(isRunning && !isBenchmarking);
        m_pauseButton?.SetEnabled(isRunning && !isBenchmarking);
        m_agentCountSlider?.SetEnabled(!isRunning && !isBenchmarking);
        m_benchmarkButton?.SetEnabled(!isRunning && !isBenchmarking);

        if (isBenchmarking) return;

        if (!isRunning)
        {
            if (m_pauseButton != null) m_pauseButton.text = "▶︎";
            SetStatusLabel(SimMode.NoSimulation);
        }
        else if (isPaused)
        {
            if (m_pauseButton != null) m_pauseButton.text = "▶︎";
            SetStatusLabel(SimMode.Paused);
        }
        else
        {
            if (m_pauseButton != null) m_pauseButton.text = "❚❚";
            SetStatusLabel(SimMode.Running);
        }
    }

    private void Update()
    {
        if (m_root == null) return;

        if (crowdManager != null)
        {
            bool isRunning = crowdManager.IsSimulationRunning();
            bool isPaused = crowdManager.IsPaused();
            bool isBenchmarking = benchmarkRunner != null && benchmarkRunner.IsRunning;

            if (isRunning != m_wasRunning || isPaused != m_wasPaused || isBenchmarking != m_wasBenchmarking)
            {
                if (m_wasBenchmarking && !isBenchmarking && m_agentCountSlider != null)
                    m_agentCountSlider.SetValueWithoutNotify(crowdManager.agentCount);

                UpdateUI();
                UpdateMemoryUI();
            }
        }

        FrameTimingManager.CaptureFrameTimings();
        uint count = FrameTimingManager.GetLatestTimings((uint)m_frameTimings.Length, m_frameTimings);
        for (int i = 0; i < count; i++)
        {
            if (m_frameTimings[i].gpuFrameTime > 0)
            {
                m_accumulatedGpuMs += m_frameTimings[i].gpuFrameTime;
                m_gpuSampleCount++;
                break;
            }
        }

        m_accumulatedDeltaTime += Time.unscaledDeltaTime;
        m_frameCount++;
        m_timer += Time.unscaledDeltaTime;

        if (m_timer >= uiRefreshInterval)
        {
            UpdateRealTimeUI();
            m_timer = 0f;
            m_accumulatedDeltaTime = 0f;
            m_frameCount = 0;
            m_accumulatedGpuMs = 0;
            m_gpuSampleCount = 0;
        }
    }

    private void UpdateRealTimeUI()
    {
        // FPS & Frame
        float avgDeltaMs = (m_accumulatedDeltaTime / Mathf.Max(m_frameCount, 1)) * 1000f;
        float fps = 1000f / Mathf.Max(avgDeltaMs, 0.001f);
        if (m_fpsLabel != null)
            m_fpsLabel.text = $"{fps:F1} FPS ({avgDeltaMs:F2} ms)";

        // CPU usage
        if (m_cpuUsageLabel != null)
        {
            double cpuMs = GetRecorderAverageMs(m_mainThreadRecorder);
            m_cpuUsageLabel.text = $"{cpuMs:F2} ms";
        }

        // GPU usage
        if (m_gpuUsageLabel != null)
        {
            if (m_gpuSampleCount > 0)
            {
                double avgGpuMs = m_accumulatedGpuMs / m_gpuSampleCount;
                m_gpuUsageLabel.text = $"{avgGpuMs:F2} ms";
            }
            else
            {
                m_gpuUsageLabel.text = "Waiting GPU...";
            }
        }

        UpdateMemoryUI();
    }

    private void UpdateMemoryUI()
    {
        if (m_systemMemoryLabel != null)
        {
            float managedRamMB = Profiler.GetMonoUsedSizeLong() / (1024f * 1024f);
            m_systemMemoryLabel.text = $"{managedRamMB:F1} MB / {SystemInfo.systemMemorySize} MB";
        }

        // Allocated GPU buffers memory
        if (m_gpuMemoryLabel != null && crowdManager != null)
        {
            float buffersMB = crowdManager.GetAllocatedBufferMemoryMB();
            m_gpuMemoryLabel.text = $"{buffersMB:F2} MB (Buffers) / {SystemInfo.graphicsMemorySize} MB";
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
        if (m_statusLabel == null) return;

        switch (mode)
        {
            case SimMode.NoSimulation:
                m_statusLabel.text = "No simulation";
                m_statusLabel.style.color = Color.red;
                break;
            case SimMode.Running:
                m_statusLabel.text = "Simulation running";
                m_statusLabel.style.color = Color.green;
                break;
            case SimMode.Paused:
                m_statusLabel.text = "Simulation paused";
                m_statusLabel.style.color = Color.yellow;
                break;
        }
    }
}
