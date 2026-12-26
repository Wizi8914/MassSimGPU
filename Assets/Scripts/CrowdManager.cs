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

    [Header("Mouse Follow")]
    public bool followMouse = true;
    public float attractionStrength = 12f;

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
        if (simShader == null || agentMaterial == null || selectedMesh == null)
        {
            Debug.LogError($"Missing setup reference (Shader: {simShader != null}, Material: {agentMaterial != null}, Mesh ({meshType}): {selectedMesh != null}).");
            return;
        }

        // Ensure no leaked buffers exist before allocating
        ReleaseBuffers();

        _isPaused = false;
        _agentsStarted = true;
        _simulatedAgentCount = agentCount;
        Application.targetFrameRate = -1;

        // SoA buffers: float3 (12 bytes) for position/velocity, packed RGBA8 uint (4 bytes) for color
        _posBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _simulatedAgentCount, sizeof(float) * 3);
        _velBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _simulatedAgentCount, sizeof(float) * 3);
        _colorBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, _simulatedAgentCount, sizeof(uint));

        Vector3[] initPos = new Vector3[_simulatedAgentCount];
        Vector3[] initVel = new Vector3[_simulatedAgentCount];
        float half = arenaSize * 0.5f;

        for (int i = 0; i < _simulatedAgentCount; i++)
        {
            initPos[i] = new Vector3(Random.Range(-half, half), 0f, Random.Range(-half, half));
            Vector2 dir = Random.insideUnitCircle.normalized;
            initVel[i] = new Vector3(dir.x, 0f, dir.y) * Random.Range(agentSpeed.min, agentSpeed.max);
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
    }

    private void Update()
    {
        if (!_agentsStarted) return;

        // Keep mesh and indirect args synced if meshType is changed from the Inspector
        if (meshType != _lastMeshType)
            UpdateAgentMesh();

        if (!_isPaused)
        {
            UpdateMouseTarget();
            simShader.SetFloat("_DeltaTime", Time.deltaTime);
            simShader.Dispatch(_kernelSim, _threadGroups, 1, 1);
        }

        if (_currentMesh != null && agentMaterial != null && _argsBuffer != null && _argsBuffer.IsValid())
        {
            _renderParams.material = agentMaterial;
            Graphics.RenderMeshIndirect(_renderParams, _currentMesh, _argsBuffer, 1);
        }
    }


    private void OnDestroy()
    {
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

        return totalBytes / (1024f * 1024f);
    }
}
