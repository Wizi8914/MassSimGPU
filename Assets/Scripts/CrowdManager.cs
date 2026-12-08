using UnityEngine;

public class CrowdManager : MonoBehaviour
{
    [System.Serializable]
    private struct RangeValues
    {
        public float min;
        public float max;
    }


    [Header("Agents Settings")]
    [SerializeField] private int agentCount = 100_000;
    [SerializeField] private RangeValues agentSpeed = new RangeValues { min = 2f, max = 5f };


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

    void Start()
    {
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

        _renderParams.matProps.SetColor("_BaseColor", Color.red);

        // Compute shader setup
        _kernelSim = simShader.FindKernel("Simulate");
        _threadGroups = Mathf.CeilToInt(agentCount / 64f);

        simShader.SetBuffer(_kernelSim, "_Positions", _posBuffer);
        simShader.SetBuffer(_kernelSim, "_Velocities", _velBuffer);
        simShader.SetInt("_AgentCount", agentCount);
        simShader.SetFloat("_HalfArena", half);
    }

    void Update()
    {
        simShader.SetFloat("_DeltaTime", Time.deltaTime);
        simShader.Dispatch(_kernelSim, _threadGroups, 1, 1);

        Graphics.RenderMeshIndirect(_renderParams, agentMesh, _argsBuffer, 1);
    }

    void OnDestroy()
    {
        _posBuffer?.Release();
        _velBuffer?.Release();
        _argsBuffer?.Release();
    }
}