using UnityEngine;
using UnityEngine.UIElements;


[RequireComponent(typeof(PanelRenderer))]
public class MenuManager : MonoBehaviour
{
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


        _root.Query<Button>().ForEach(button =>
        {
            button.RegisterCallback<ClickEvent>(evt => UpdateUI());
        });

        UpdateUI();
    }

    private void UpdateUI()
    {
        if (_root == null) return;

        var startButton = _root.Q<Button>("StartButton");
        var clearButton = _root.Q<Button>("ClearButton");
        var pauseButton = _root.Q<Button>("PlayPauseButton");


        if (crowdManager.IsPaused())
            pauseButton.text = "▶︎";
        else
            pauseButton.text = "❚❚";

        if (crowdManager.IsSimulationRunning())
        {
            startButton.SetEnabled(false);
            clearButton.SetEnabled(true);
            pauseButton.SetEnabled(true);
        }
        else
        {
            startButton.SetEnabled(true);
            clearButton.SetEnabled(false);
            pauseButton.SetEnabled(false);
        }
    }
}