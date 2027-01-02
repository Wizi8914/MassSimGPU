using System;
using UnityEngine;
using UnityEngine.InputSystem;

using Random = UnityEngine.Random;

public class CrowdManager : MonoBehaviour
{
    [Serializable]
    private struct RangeValues
    {
        public float min;
        public float max;
    }

    public enum AgentColorMode
    {
        Solid = 0,
        Speed = 1,
        Direction = 2,
        Position = 3,
        Random = 4
    }

    public enum MeshType
    {
        Cube = 0,
        Sphere = 1,
        Capsule = 2,
        Cylinder = 3
    }

    [Header("Agents Settings")]
    public int agentCount = 100_000;
    [SerializeField] private RangeValues agentSpeed = new RangeValues { min = 2f, max = 5f };
    [SerializeField] private Color baseColor = new Color(0.2f, 0.8f, 1.0f, 1.0f);
    public AgentColorMode curentColorMode = AgentColorMode.Direction;
    public MeshType meshType = MeshType.Cube;

    [Header("Arena Settings")]
    [SerializeField] private float arenaSize = 200f;

    [Header("Meshes")]
    [SerializeField] private Mesh cubeMesh;
    [SerializeField] private Mesh sphereMesh;
    [SerializeField] private Mesh capsuleMesh;
    [SerializeField] private Mesh cylinderMesh;

    [Header("Setup")]
    [SerializeField] private Material agentMaterial;
    [SerializeField] private ComputeShader simShader;
    [SerializeField] private ComputeShader gridShader;
    [SerializeField] private ComputeShader crossroadShader;

    [Header("Mouse Follow")]
    public bool followMouse = true;
    public float attractionStrength = 12f;

    [Header("CrossRoad Simulation")]
    [SerializeField] private bool shibuyaMode = true;
    [SerializeField] private float coridorHalfWidth = 20f;
    [SerializeField] private float steering = 4f;
    private int _kernelCrossroad;

    private Camera _mainCamera;
    private BenchmarkRunner benchmarkRunner;

    private GraphicsBuffer _posBuffer;
    private GraphicsBuffer _velBuffer;
    private GraphicsBuffer _colorBuffer;
    private GraphicsBuffer _argsBuffer;

    private readonly GraphicsBuffer.IndirectDrawIndexedArgs[] _commandData = new GraphicsBuffer.IndirectDrawIndexedArgs[1];
    private RenderParams _renderParams;
    private Mesh _currentMesh;
    private MeshType _lastMeshType;

    private int _kernelSim;
    private int _kernelColor;
    private int _threadGroups;
    private int _simulatedAgentCount;

    [SerializeField, Range(0.5f, 10f)] private float cellSize = 1f;
    private const int MaxGridSize = 2000; 
    private float _activeCellSize;
    private GraphicsBuffer _cellCountsBuffer;
    private GraphicsBuffer _agentCellBuffer;
    
    private GraphicsBuffer _scanBufferA;
    private GraphicsBuffer _scanBufferB;
    private GraphicsBuffer _cellEndsBuffer;
    private int _kernelScan;
    
    private int _kernelClear;
    private int _kernelCount;
    private int _gridSize;
    private int _cellGroups;
    private bool _showGrid;
    [SerializeField] private Shader gridLineShader;
    private Material _gridLineMaterial;
    [SerializeField, Range(1f, 10f)] private float gridLineWidth = 3f;   // in screen pixels

    private bool _isPaused = false;
    private bool _agentsStarted = false;

    private void Awake()
    {
        if (simShader != null)
        {
            _kernelSim = simShader.FindKernel("Simulate");
            _kernelColor = simShader.FindKernel("UpdateColors");
        }

        _currentMesh = GetSelectedMesh();
        _lastMeshType = meshType;
        
        if (_mainCamera == null)
                _mainCamera = Camera.main;

        if (gameObject.TryGetComponent(out BenchmarkRunner runner))
            benchmarkRunner = runner;
    }

    public void StartAgents()
    {
        if (_agentsStarted) return;

        Mesh selectedMesh = GetSelectedMesh();
        if (simShader == null || agentMaterial == null || selectedMesh == null || gridShader == null || crossroadShader == null)
        {
            Debug.LogError($"Missing setup reference (Shader: {simShader != null}, Material: {agentMaterial != null}, Mesh ({meshType}): {selectedMesh != null}).");
            return;
        }

        ReleaseBuffers();

        _isPaused = false;
        _agentsStarted = true;
        _simulatedAgentCount = agentCount;
        Application.targetFrameRate = -1;

        
        _posBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _simulatedAgentCount, sizeof(float) * 3);
        _velBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _simulatedAgentCount, sizeof(float) * 3);
        _colorBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _simulatedAgentCount, sizeof(uint));

        Vector3[] initPos = new Vector3[_simulatedAgentCount];
        Vector3[] initVel = new Vector3[_simulatedAgentCount];
        float half = arenaSize * 0.5f;


        // Init Agents
        for (int i = 0; i < _simulatedAgentCount; i++)
        {
            float speed = Random.Range(agentSpeed.min, agentSpeed.max);

            if (shibuyaMode)
            {
                bool alongX = (i & 1) == 0; // Alternate between X and Z corridors
                float along = Random.Range(-half, half);
                float across = Random.Range(-coridorHalfWidth, coridorHalfWidth);

                initPos[i] = alongX ? new Vector3(along, 0f, across) : new Vector3(across, 0f, along);
                initVel[i] = (alongX ? Vector3.right : Vector3.forward) * speed;
            }
            else
            {
                initPos[i] = new Vector3(Random.Range(-half, half), 0f, Random.Range(-half, half));
                Vector2 dir = Random.insideUnitCircle.normalized;
                initVel[i] = new Vector3(dir.x, 0f, dir.y) * Random.Range(agentSpeed.min, agentSpeed.max);
            }

        }

        _posBuffer.SetData(initPos);
        _velBuffer.SetData(initVel);

        _argsBuffer = new GraphicsBuffer(
            GraphicsBuffer.Target.IndirectArguments,
            1,
            GraphicsBuffer.IndirectDrawIndexedArgs.size
        );

        UpdateAgentMesh();

        _renderParams = new RenderParams(agentMaterial)
        {
            worldBounds = new Bounds(Vector3.zero, new Vector3(arenaSize * 2f, 50f, arenaSize * 2f)),
            matProps = new MaterialPropertyBlock()
        };

        _renderParams.matProps.SetBuffer("_Positions", _posBuffer);
        _renderParams.matProps.SetBuffer("_Colors", _colorBuffer);

        // Compute shader setup (buffers must be bound per kernel in Unity)
        _kernelSim = simShader.FindKernel("Simulate");
        _kernelColor = simShader.FindKernel("UpdateColors");
        _threadGroups = Mathf.CeilToInt(_simulatedAgentCount / 64f);

        simShader.SetBuffer(_kernelSim, "_Positions", _posBuffer);
        simShader.SetBuffer(_kernelSim, "_Velocities", _velBuffer);
        simShader.SetBuffer(_kernelSim, "_Colors", _colorBuffer);

        simShader.SetBuffer(_kernelColor, "_Positions", _posBuffer);
        simShader.SetBuffer(_kernelColor, "_Velocities", _velBuffer);
        simShader.SetBuffer(_kernelColor, "_Colors", _colorBuffer);

        simShader.SetInt("_AgentCount", _simulatedAgentCount);
        simShader.SetFloat("_HalfArena", half);
        simShader.SetFloat("_MaxSpeed", agentSpeed.max);

        PushColorParameters();
        simShader.Dispatch(_kernelColor, _threadGroups, 1, 1);


        // Crossroad simulation setup
        _kernelCrossroad = crossroadShader.FindKernel("Simulate");
        crossroadShader.SetBuffer(_kernelCrossroad, "_Positions", _posBuffer);
        crossroadShader.SetBuffer(_kernelCrossroad, "_Velocities", _velBuffer);
        
        crossroadShader.SetInt("_AgentCount", _simulatedAgentCount);
        crossroadShader.SetFloat("_HalfArena", half);
        crossroadShader.SetFloat("_MinSpeed", agentSpeed.min);
        crossroadShader.SetFloat("_MaxSpeed", agentSpeed.max);
        crossroadShader.SetFloat("_SteeringStrength", steering);

        // Spatial grid setup

        gridShader.SetInt("_AgentCount", _simulatedAgentCount);
        gridShader.SetFloat("_HalfArena", half);

        BuildGrid();
    }

    

    private Mesh GetSelectedMesh()
    {
        return meshType switch
        {
            MeshType.Cube => cubeMesh,
            MeshType.Sphere => sphereMesh,
            MeshType.Capsule => capsuleMesh,
            MeshType.Cylinder => cylinderMesh,
            _ => cubeMesh
        };
    }

    public void UpdateAgentMesh()
    {
        _currentMesh = GetSelectedMesh();
        _lastMeshType = meshType;

        if (!_agentsStarted || _argsBuffer == null || !_argsBuffer.IsValid() || _currentMesh == null)
            return;

        _commandData[0].indexCountPerInstance = _currentMesh.GetIndexCount(0);
        _commandData[0].instanceCount = (uint)_simulatedAgentCount;
        _commandData[0].startIndex = _currentMesh.GetIndexStart(0);
        _commandData[0].baseVertexIndex = _currentMesh.GetBaseVertex(0);
        _commandData[0].startInstance = 0;

        _argsBuffer.SetData(_commandData);
    }

    public void UpdateAgentMaterial()
    {
        if (!_agentsStarted) return;

        _renderParams.material = agentMaterial;

        if (simShader != null && _colorBuffer != null && _colorBuffer.IsValid())
        {
            PushColorParameters();
            // Dispatch once immediately so static modes and paused states update right away
            simShader.Dispatch(_kernelColor, _threadGroups, 1, 1);
        }
    }

    private void PushColorParameters()
    {
        Color gpuBaseColor = QualitySettings.activeColorSpace == ColorSpace.Linear
            ? baseColor.linear
            : baseColor;

        simShader.SetInt("_ColorMode", (int)curentColorMode);
        simShader.SetVector("_BaseColor", gpuBaseColor);
    }

    public bool ShowGrid => _showGrid;
    public float CellSize => cellSize;

    public float GridLineWidth
    {
        get => gridLineWidth;
        set => gridLineWidth = Mathf.Clamp(value, 1f, 10f);
    }

    // Read by StartAgents, so it only applies to the next simulation
    public void SetShowGrid(bool show)
    {
        _showGrid = show;
        ApplyGridView();
    }

    public void SetCellSize(float size)
    {
        cellSize = Mathf.Clamp(size, 0.5f, 10f);
        if (!_agentsStarted) return;

        ReleaseGridBuffers();
        BuildGrid();
    }

    private void BuildGrid()
    {
        _activeCellSize = Mathf.Max(cellSize, arenaSize / MaxGridSize);
        _gridSize = Mathf.CeilToInt(arenaSize / _activeCellSize);
        int cellCount = _gridSize * _gridSize;
        _cellGroups = Mathf.CeilToInt(cellCount / 64f);

        _cellCountsBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount, sizeof(uint));
        _agentCellBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _simulatedAgentCount, sizeof(uint));


        // Prefix sum buffers
        _scanBufferA = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount, sizeof(uint));
        _scanBufferB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cellCount, sizeof(uint));
        _kernelScan = gridShader.FindKernel("PrefixSum");

        _kernelClear = gridShader.FindKernel("ClearCellCounts");
        _kernelCount = gridShader.FindKernel("CountAgents");

        gridShader.SetBuffer(_kernelClear, "_CellCounts", _cellCountsBuffer);
        gridShader.SetBuffer(_kernelCount, "_CellCounts", _cellCountsBuffer);
        gridShader.SetBuffer(_kernelCount, "_AgentCells", _agentCellBuffer);
        gridShader.SetBuffer(_kernelCount, "_Positions", _posBuffer);

        gridShader.SetInt("_GridSize", _gridSize);
        gridShader.SetFloat("_CellSize", _activeCellSize);

        gridShader.Dispatch(_kernelClear, _cellGroups, 1, 1);
        gridShader.Dispatch(_kernelCount, _threadGroups, 1, 1);

        _renderParams.matProps.SetBuffer("_AgentCells", _agentCellBuffer);
        _renderParams.matProps.SetBuffer("_CellCounts", _cellCountsBuffer);
        _renderParams.matProps.SetInteger("_GridSize", _gridSize);
        ApplyGridView();
    }

    private void ReleaseGridBuffers()
    {
        _cellCountsBuffer?.Release();
        _cellCountsBuffer = null;

        _agentCellBuffer?.Release();
        _agentCellBuffer = null;
    }

    private void ApplyGridView()
    {
        if (!_agentsStarted) return;
        _renderParams.matProps.SetInteger("_ShowGrid", _showGrid ? 1 : 0);
    }

    public void PauseSimulation()
    {
        _isPaused = true;
    }

    public void ResumeSimulation()
    {
        _isPaused = false;
    }

    public void ClearSimulation()
    {
        _agentsStarted = false;
        _isPaused = false;
        _threadGroups = 0;
        _simulatedAgentCount = 0;

        ReleaseBuffers();

        // Free temporary initialization arrays from managed heap
        GC.Collect();
    }

    private void ReleaseBuffers()
    {
        _posBuffer?.Release();
        _posBuffer = null;

        _velBuffer?.Release();
        _velBuffer = null;

        _colorBuffer?.Release();
        _colorBuffer = null;

        _argsBuffer?.Release();
        _argsBuffer = null;

        ReleaseGridBuffers();
    }

    private void Update()
    {
        if (!_agentsStarted) return;

        // Keep mesh and indirect args synced if meshType is changed from the Inspector
        if (meshType != _lastMeshType) UpdateAgentMesh();

        if (!_isPaused)
        {
            UpdateMouseTarget();
            simShader.SetFloat("_DeltaTime", Time.deltaTime);

            DispatchGrid();

            if (shibuyaMode)
            {
                crossroadShader.SetFloat("_DeltaTime", Time.deltaTime);
                crossroadShader.Dispatch(_kernelCrossroad, _threadGroups, 1, 1);
                simShader.Dispatch(_kernelColor, _threadGroups, 1, 1);
            }
            else simShader.Dispatch(_kernelSim, _threadGroups, 1, 1);
            
        }

        if (_showGrid) DrawGridLines();

        if (_currentMesh != null && agentMaterial != null && _argsBuffer != null && _argsBuffer.IsValid())
        {
            _renderParams.material = agentMaterial;
            Graphics.RenderMeshIndirect(_renderParams, _currentMesh, _argsBuffer, 1);
        }
    }


    private void DrawGridLines()
    {
        if (_gridLineMaterial == null)
        {
            // Assign the shader in the Inspector for builds: Shader.Find may not include it
            Shader shader = gridLineShader != null ? gridLineShader : Shader.Find("Custom/GridLines");
            if (shader == null) return;
            _gridLineMaterial = new Material(shader);
        }

        _gridLineMaterial.SetFloat("_HalfArena", arenaSize * 0.5f);
        _gridLineMaterial.SetFloat("_CellSize", _activeCellSize);
        _gridLineMaterial.SetFloat("_LineWidth", gridLineWidth);

        RenderParams rp = new RenderParams(_gridLineMaterial) { worldBounds = _renderParams.worldBounds };
        Graphics.RenderPrimitives(rp, MeshTopology.Triangles, 6);
    }

    private void OnDestroy()
    {
        if (_gridLineMaterial != null) Destroy(_gridLineMaterial);
        ReleaseBuffers();
    }

    public bool IsPaused() => _isPaused;
    public bool IsSimulationRunning() => _agentsStarted;
    public int GetThreadGroup() => _threadGroups;
    public int getSimulatedAgentCount() => _agentsStarted ? _simulatedAgentCount : 0;

    public Vector3 getKernelThreadGroupSize()
    {
        if (simShader == null) return Vector3.zero;
        simShader.GetKernelThreadGroupSizes(_kernelSim, out uint x, out uint y, out uint z);
        return new Vector3(x, y, z);
    }

    private void UpdateMouseTarget()
    {
        if (benchmarkRunner.IsRunning) return;

        bool active = false;

        if (followMouse)
        {
            if (_mainCamera != null && TryGetPointerPosition(out Vector2 screenPos, out bool isPressed) && isPressed)
            {
                Ray ray = _mainCamera.ScreenPointToRay(screenPos);
                Plane groundPlane = new Plane(Vector3.up, Vector3.zero);
                if (groundPlane.Raycast(ray, out float enter))
                {
                    simShader.SetVector("_TargetPos", ray.GetPoint(enter));
                    active = true;
                }
            }
        }

        simShader.SetInt("_FollowMouse", active ? 1 : 0);
        simShader.SetFloat("_AttractionStrength", attractionStrength);
    }


    private static bool TryGetPointerPosition(out Vector2 screenPos, out bool isPressed)
    {
        Mouse mouse = Mouse.current;
        if (mouse != null)
        {
            screenPos = mouse.position.ReadValue();
            isPressed = mouse.rightButton.isPressed;
            return true;
        }

        screenPos = Vector2.zero;
        isPressed = false;
        return false;
    }

    

    public float GetAllocatedBufferMemoryMB()
    {
        long totalBytes = 0;
        if (_posBuffer != null && _posBuffer.IsValid()) totalBytes += (long)_posBuffer.count * _posBuffer.stride;
        if (_velBuffer != null && _velBuffer.IsValid()) totalBytes += (long)_velBuffer.count * _velBuffer.stride;
        if (_colorBuffer != null && _colorBuffer.IsValid()) totalBytes += (long)_colorBuffer.count * _colorBuffer.stride;
        if (_argsBuffer != null && _argsBuffer.IsValid()) totalBytes += (long)_argsBuffer.count * _argsBuffer.stride;

        if (_cellCountsBuffer != null && _cellCountsBuffer.IsValid()) totalBytes += (long)_cellCountsBuffer.count * _cellCountsBuffer.stride;
        if (_agentCellBuffer != null && _agentCellBuffer.IsValid()) totalBytes += (long)_agentCellBuffer.count * _agentCellBuffer.stride;

        return totalBytes / (1024f * 1024f);
    }



    [ContextMenu("Check Grid")]
    private void CheckGrid()
    {
        if (_cellCountsBuffer == null) return;
        
        uint[] cellCounts = new uint[_cellCountsBuffer.count];
        _cellCountsBuffer.GetData(cellCounts);

        long total = 0;
        foreach (uint count in cellCounts) total += count;
        Debug.Log($"Agent in grid: {total} / {_simulatedAgentCount}");

        uint[] cellEnds = new uint[_cellEndsBuffer.count];
        _cellEndsBuffer.GetData(cellEnds);

        uint expected = 0;
        int errors = 0;
        for (int c = 0; c < cellCounts.Length; c++)
        {
            expected += cellCounts[c];
            if (cellEnds[c] != expected) errors++;
        }

        Debug.Log($"Prefix sum errors: {errors}, last value: {cellEnds[^1]}");
    }

    private void DispatchGrid()
    {
        gridShader.Dispatch(_kernelClear, _cellGroups, 1, 1);
        gridShader.Dispatch(_kernelCount, _threadGroups, 1, 1);

        GraphicsBuffer input = _cellCountsBuffer;
        GraphicsBuffer output = _scanBufferA;

        for (int offset = 1; offset < _cellCountsBuffer.count; offset *= 2)
        {
            gridShader.SetInt("_ScanOffset", offset);
            gridShader.SetBuffer(_kernelScan, "_ScanInput", input);
            gridShader.SetBuffer(_kernelScan, "_ScanOutput", output);
            gridShader.Dispatch(_kernelScan, _cellGroups, 1, 1);

            input = output;
            output = input == _scanBufferA ? _scanBufferB : _scanBufferA;
        }

        _cellEndsBuffer = input;
    }
}
