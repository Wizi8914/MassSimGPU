using UnityEngine;
using UnityEngine.UIElements;
using System.Diagnostics;
using UnityEngine.AdaptivePerformance;



[RequireComponent(typeof(PanelRenderer))]
public class MenuManager : MonoBehaviour
{
    enum SimMode
    {
        NoSimulation,
        Running,
        Paused
    }


    [SerializeField] private CrowdManager crowdManager;

    private PanelRenderer panelRenderer;
    private VisualElement _root;


    private void Awake()
    {
        panelRenderer = GetComponent<PanelRenderer>();
    }

    private void OnEnable()
    {
        if (panelRenderer != null)
            panelRenderer.RegisterUIReloadCallback(OnUIReload);
    }

    private void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        _root = root;

        var startButton = _root.Q<Button>("StartButton");
        startButton.clicked += () => crowdManager.StartAgents();
        

        var clearButton = _root.Q<Button>("ClearButton");
        clearButton.clicked += () => crowdManager.ClearSimulation();
        

        var pauseButton = _root.Q<Button>("PlayPauseButton");
        pauseButton.clicked += () =>
        {
            if (crowdManager.IsPaused())
                crowdManager.ResumeSimulation();
            
            else
                crowdManager.PauseSimulation();
            
        };

        _root.Query<Button>().ForEach(button => button.RegisterCallback<ClickEvent>(evt => UpdateUI()));

        var ColorModeDropdown = _root.Q<EnumField>("ColorModeDropdown");
        ColorModeDropdown.Init(crowdManager.curentColorMode);
        ColorModeDropdown.RegisterValueChangedCallback(evt =>
        {
            crowdManager.curentColorMode = (CrowdManager.AgentColorMode)evt.newValue;
            crowdManager.UpdateAgentMaterial();
            UpdateUI();
        });

        var AgentCountSlider = _root.Q<SliderInt>("AgentCountSlider");
        AgentCountSlider.value = crowdManager.agentCount;
        AgentCountSlider.RegisterValueChangedCallback(evt =>
        {
            crowdManager.agentCount = (int)evt.newValue;
            UpdateUI();
        });

        UpdateUI();
    }

    private void UpdateUI()
    {
        if (_root == null) return;


        var AgentCountLabel = _root.Q<Label>("AgentCountLabel");
        AgentCountLabel.text = crowdManager.getSimulatedAgentCount().ToString();

        var ThreadGroupLabel = _root.Q<Label>("ThreadGroupLabel");
        ThreadGroupLabel.text = crowdManager.GetThreadGroup().ToString();

        var agentCountSlider = _root.Q<SliderInt>("AgentCountSlider");


        var KernelThreadGroupSizeLabel = _root.Q<Label>("KernelThreadGroupSizeLabel");
        KernelThreadGroupSizeLabel.text =
        $"x: {crowdManager.getKernelThreadGroupSize().x}, y: {crowdManager.getKernelThreadGroupSize().y}, z: {crowdManager.getKernelThreadGroupSize().z}";

        var startButton = _root.Q<Button>("StartButton");
        var clearButton = _root.Q<Button>("ClearButton");
        var pauseButton = _root.Q<Button>("PlayPauseButton");

        if (crowdManager.IsPaused())
        {
            pauseButton.text = "▶︎";
            SetStatusLabel(SimMode.Paused);
        }
        else
        {
            pauseButton.text = "❚❚";
            SetStatusLabel(crowdManager.IsSimulationRunning() ? SimMode.Running : SimMode.NoSimulation);
        }

        if (crowdManager.IsSimulationRunning())
        {
            startButton.SetEnabled(false);
            clearButton.SetEnabled(true);
            pauseButton.SetEnabled(true);
            agentCountSlider.SetEnabled(false);
            SetStatusLabel(crowdManager.IsPaused() ? SimMode.Paused : SimMode.Running);
        }
        else
        {
            startButton.SetEnabled(true);
            clearButton.SetEnabled(false);
            pauseButton.SetEnabled(false);
            agentCountSlider.SetEnabled(true);
            SetStatusLabel(SimMode.NoSimulation);
        }
    }

    void Update()
    {
        UpdateRealTimeUI();
    }

    void UpdateRealTimeUI()
    {
        var FPSLabel = _root.Q<Label>("FPSLabel");
        FPSLabel.text = $"FPS: {1f / Time.unscaledDeltaTime:F2}";

        var CpuUsageLabel = _root.Q<Label>("CpuUsageLabel");
        CpuUsageLabel.text = $"{SystemInfo.processorCount} cores, {SystemInfo.processorFrequency} MHz";

        var GpuNameLabel = _root.Q<Label>("GpuNameLabel");
        GpuNameLabel.text = $"{SystemInfo.graphicsDeviceName} ({SystemInfo.graphicsMemorySize} MB)";


        var GpuUsageLabel = _root.Q<Label>("GpuUsageLabel");
        //var gpuStats = UnityEngine.AdaptivePerformance.Provider.AdaptivePerformanceSubsystem.Instance?.GetGpuPerformanceLevel();        

        var UsedGpuMemoryLabel = _root.Q<Label>("GpuMemoryLabel");

    }

    private void SetStatusLabel(SimMode mode)
    {
        var statusLabel = _root.Q<Label>("StatusLabel");

        switch (mode)
        {
            case SimMode.NoSimulation:
                statusLabel.text = "No simulation";
                statusLabel.style.color = Color.red;
                break;
            case SimMode.Running:
                statusLabel.text = "Simulation running";
                statusLabel.style.color = Color.green;
                break;
            case SimMode.Paused:
                statusLabel.text = "Simulation paused";
                statusLabel.style.color = Color.yellow;
                break;
        }
    }
}