using UnityEngine;

public class CrowdManager : MonoBehaviour
{
    [System.Serializable]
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
        Position = 3
    }


    [Header("Agents Settings")]
    public int agentCount = 100_000;
    [SerializeField] private RangeValues agentSpeed = new RangeValues { min = 2f, max = 5f };
    public AgentColorMode curentColorMode = AgentColorMode.Direction;


    [Header("Arena Settings")]
    [SerializeField] private float arenaSize = 200f;

    [Header("Setup")]
    [SerializeField] private Mesh agentMesh;
    [SerializeField] private Material agentMaterial;
    [SerializeField] private ComputeShader simShader;

    private GraphicsBuffer _posBuffer;
    private GraphicsBuffer _velBuffer;
    private GraphicsBuffer _argsBuffer;

    private RenderParams _renderParams;
    private int _kernelSim;
    private int _threadGroups;

    private bool _isPaused = false;
    private bool _agentsStarted = false;

    public void StartAgents()
    {
        if (_agentsStarted) return;

        _isPaused = false;
        _agentsStarted = true;

        Application.targetFrameRate = -1;

        // SoA buffers (float3 = 12 bytes)
        _posBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, agentCount, sizeof(float) * 3);
        _velBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, agentCount, sizeof(float) * 3);

        Vector3[] initPos = new Vector3[agentCount];
        Vector3[] initVel = new Vector3[agentCount];
        float half = arenaSize * 0.5f;

        for (int i = 0; i < agentCount; i++)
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

        var commandData = new GraphicsBuffer.IndirectDrawIndexedArgs[1];
        commandData[0].indexCountPerInstance = agentMesh.GetIndexCount(0);
        commandData[0].instanceCount = (uint)agentCount;
        commandData[0].startIndex = agentMesh.GetIndexStart(0);
        commandData[0].baseVertexIndex = agentMesh.GetBaseVertex(0);
        commandData[0].startInstance = 0;
        _argsBuffer.SetData(commandData);

        // Render config
        _renderParams = new RenderParams(agentMaterial)
        {
            worldBounds = new Bounds(Vector3.zero, new Vector3(arenaSize * 2f, 50f, arenaSize * 2f)),
            matProps = new MaterialPropertyBlock()
        };

        _renderParams.matProps.SetBuffer("_Positions", _posBuffer);
        _renderParams.matProps.SetBuffer("_Velocities", _velBuffer);
        _renderParams.matProps.SetInteger("_ColorMode", (int)curentColorMode);
        _renderParams.matProps.SetFloat("_MaxSpeed", agentSpeed.max);

        // Compute shader setup
        _kernelSim = simShader.FindKernel("Simulate");
        _threadGroups = Mathf.CeilToInt(agentCount / 64f);

        
        simShader.SetBuffer(_kernelSim, "_Positions", _posBuffer);
        simShader.SetBuffer(_kernelSim, "_Velocities", _velBuffer);
        simShader.SetInt("_AgentCount", agentCount);
        simShader.SetFloat("_HalfArena", half);
    }

    public void UpdateAgentMaterial()
    {
        _renderParams.matProps.SetInteger("_ColorMode", (int)curentColorMode);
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
        Vector3[] initPos = new Vector3[agentCount];
        Vector3[] initVel = new Vector3[agentCount];

        _posBuffer.SetData(initPos);
        _velBuffer.SetData(initVel);

        _agentsStarted = false;
        _isPaused = true;
    }

    void Update()
    {
        if (!_agentsStarted) return;

        simShader.SetFloat("_DeltaTime", _isPaused ? 0f : Time.deltaTime);
        simShader.Dispatch(_kernelSim, _threadGroups, 1, 1);

        Graphics.RenderMeshIndirect(_renderParams, agentMesh, _argsBuffer, 1);
    }

    public bool IsPaused()
    {
        return _isPaused;
    }

    public bool IsSimulationRunning()
    {
        return _agentsStarted;
    }

    void OnDestroy()
    {
        _posBuffer?.Release();
        _velBuffer?.Release();
        _argsBuffer?.Release();
    }

    public int GetThreadGroup()
    {
        return _threadGroups;
    }

    public int getSimulatedAgentCount()
    {
        // get the real number of agents being simulated
        return _agentsStarted ? agentCount : 0; 
    }

    public Vector3 getKernelThreadGroupSize()
    {
        uint x, y, z;
        simShader.GetKernelThreadGroupSizes(_kernelSim, out x, out y, out z);
        return new Vector3(x, y, z);
    }
}