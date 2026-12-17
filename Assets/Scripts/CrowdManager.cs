using System;
using UnityEngine;
using Random = UnityEngine.Random;

public class CrowdManager : MonoBehaviour
{
    [Serializable]
    private struct RangeValues
    {
        public float min;
        public float max;
    }

    public enum MeshType
    {
        Cube = 0,
        Sphere = 1,
        Capsule = 2,
        Cylinder = 3,
        Custom = 4
    }

    public enum AgentColorMode
    {
        Solid = 0,
        Speed = 1,
        Direction = 2,
        Position = 3,
        Random = 4
    }

    [Header("Agents Settings")]
    public int agentCount = 100_000;
    [SerializeField] private RangeValues agentSpeed = new RangeValues { min = 2f, max = 5f };
    public AgentColorMode curentColorMode = AgentColorMode.Direction;

    [Header("Arena Settings")]
    [SerializeField] private float arenaSize = 200f;

    [Header("Setup")]
    [SerializeField] private MeshType meshType = MeshType.Cube;
    [SerializeField] private Mesh[] primitiveMeshes; // Cube, Sphere, Capsule, Cylinder
    [SerializeField] private Mesh customAgentMesh;
    [SerializeField] private Material agentMaterial;
    [SerializeField] private ComputeShader simShader;

    private GraphicsBuffer m_posBuffer;
    private GraphicsBuffer m_velBuffer;
    private GraphicsBuffer m_argsBuffer;

    private RenderParams m_renderParams;
    private int m_kernelSim;
    private int m_threadGroups;

    private bool m_isPaused = false;
    private bool m_agentsStarted = false;

    private void Awake()
    {
        if (simShader != null)
            m_kernelSim = simShader.FindKernel("Simulate");
    }

    public void StartAgents()
    {
        if (m_agentsStarted) return;

        // Ensure no leaked buffers exist before allocating
        ReleaseBuffers();

        m_isPaused = false;
        m_agentsStarted = true;
        Application.targetFrameRate = -1;

        // SoA buffers (float3 = 12 bytes)
        m_posBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, agentCount, sizeof(float) * 3);
        m_velBuffer = new GraphicsBuffer(GraphicsBuffer.Target.Structured, agentCount, sizeof(float) * 3);

        Vector3[] initPos = new Vector3[agentCount];
        Vector3[] initVel = new Vector3[agentCount];
        float half = arenaSize * 0.5f;

        for (int i = 0; i < agentCount; i++)
        {
            initPos[i] = new Vector3(Random.Range(-half, half), 0f, Random.Range(-half, half));
            Vector2 dir = Random.insideUnitCircle.normalized;
            initVel[i] = new Vector3(dir.x, 0f, dir.y) * Random.Range(agentSpeed.min, agentSpeed.max);
        }

        m_posBuffer.SetData(initPos);
        m_velBuffer.SetData(initVel);

        m_argsBuffer = new GraphicsBuffer(
            GraphicsBuffer.Target.IndirectArguments,
            1,
            GraphicsBuffer.IndirectDrawIndexedArgs.size
        );

        var commandData = new GraphicsBuffer.IndirectDrawIndexedArgs[1];
        commandData[0].indexCountPerInstance = customAgentMesh.GetIndexCount(0);
        commandData[0].instanceCount = (uint)agentCount;
        commandData[0].startIndex = customAgentMesh.GetIndexStart(0);
        commandData[0].baseVertexIndex = customAgentMesh.GetBaseVertex(0);
        commandData[0].startInstance = 0;
        m_argsBuffer.SetData(commandData);

        // Render config
        m_renderParams = new RenderParams(agentMaterial)
        {
            worldBounds = new Bounds(Vector3.zero, new Vector3(arenaSize * 2f, 50f, arenaSize * 2f)),
            matProps = new MaterialPropertyBlock()
        };

        m_renderParams.matProps.SetBuffer("_Positions", m_posBuffer);
        m_renderParams.matProps.SetBuffer("_Velocities", m_velBuffer);
        m_renderParams.matProps.SetInteger("_ColorMode", (int)curentColorMode);
        m_renderParams.matProps.SetFloat("_MaxSpeed", agentSpeed.max);
        m_renderParams.matProps.SetFloat("_HalfArena", half);

        // Compute shader setup
        m_kernelSim = simShader.FindKernel("Simulate");
        m_threadGroups = Mathf.CeilToInt(agentCount / 64f);

        simShader.SetBuffer(m_kernelSim, "_Positions", m_posBuffer);
        simShader.SetBuffer(m_kernelSim, "_Velocities", m_velBuffer);
        simShader.SetInt("_AgentCount", agentCount);
        simShader.SetFloat("_HalfArena", half);
    }

    public void UpdateAgentMaterial()
    {
        if (!m_agentsStarted || m_renderParams.matProps == null) return;
        m_renderParams.matProps.SetInteger("_ColorMode", (int)curentColorMode);
    }

    public void PauseSimulation()
    {
        m_isPaused = true;
    }

    public void ResumeSimulation()
    {
        m_isPaused = false;
    }

    public void ClearSimulation()
    {
        m_agentsStarted = false;
        m_isPaused = false;
        m_threadGroups = 0;

        ReleaseBuffers();

        // Force garbage collection to free up memory
        GC.Collect();
    }

    private void ReleaseBuffers()
    {
        m_posBuffer?.Release();
        m_posBuffer = null;

        m_velBuffer?.Release();
        m_velBuffer = null;

        m_argsBuffer?.Release();
        m_argsBuffer = null;
    }

    private void Update()
    {
        if (!m_agentsStarted) return;

        if (!m_isPaused)
        {
            simShader.SetFloat("_DeltaTime", Time.deltaTime);
            simShader.Dispatch(m_kernelSim, m_threadGroups, 1, 1);
        }

        /* RenderParams test = new RenderParams(agentMaterial)
        {
            worldBounds = new Bounds(Vector3.zero, new Vector3(arenaSize * 2f, 50f, arenaSize * 2f)),
            matProps = new MaterialPropertyBlock()
        }; */

        Graphics.RenderMeshIndirect(m_renderParams, customAgentMesh, m_argsBuffer, 1);
        //Graphics.RenderMeshIndirect(test, agentMesh, _argsBuffer, 1);
    }

    private void OnDestroy()
    {
        ReleaseBuffers();
    }

    public bool IsPaused() => m_isPaused;
    public bool IsSimulationRunning() => m_agentsStarted;
    public int GetThreadGroup() => m_threadGroups;
    public int getSimulatedAgentCount() => m_agentsStarted ? agentCount : 0;

    public Vector3 getKernelThreadGroupSize()
    {
        if (simShader == null) return Vector3.zero;
        simShader.GetKernelThreadGroupSizes(m_kernelSim, out uint x, out uint y, out uint z);
        return new Vector3(x, y, z);
    }

    public float GetAllocatedBufferMemoryMB()
    {
        long totalBytes = 0;
        if (m_posBuffer != null && m_posBuffer.IsValid()) totalBytes += (long)m_posBuffer.count * m_posBuffer.stride;
        if (m_velBuffer != null && m_velBuffer.IsValid()) totalBytes += (long)m_velBuffer.count * m_velBuffer.stride;
        if (m_argsBuffer != null && m_argsBuffer.IsValid()) totalBytes += (long)m_argsBuffer.count * m_argsBuffer.stride;

        return totalBytes / (1024f * 1024f);
    }

    public Mesh GetMesh(MeshType meshType)
    {
        switch (meshType)
        {
            case MeshType.Cube:
                return primitiveMeshes[0];
            case MeshType.Sphere:
                return primitiveMeshes[1];
            case MeshType.Capsule:
                return primitiveMeshes[2];
            case MeshType.Cylinder:
                return primitiveMeshes[3];
            case MeshType.Custom:
                return customAgentMesh;
            default:
                Debug.LogWarning("Invalid mesh type. Defaulting to Cube.");
                return primitiveMeshes[0];
        }
    }
}