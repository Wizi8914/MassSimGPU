Shader "Custom/InstancedAgent"
{
    Properties
    {
        _Scale ("Agent Scale", Float) = 0.5
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
            Cull Back

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                uint instanceID : SV_InstanceID;
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                nointerpolation half4 color : COLOR;
            };

            StructuredBuffer<float3> _Positions;
            StructuredBuffer<uint> _Colors;

            float _Scale;

            half4 UnpackColor(uint packed)
            {
                float3 rgb = float3(
                    (float)(packed & 0xFFu),
                    (float)((packed >> 8u) & 0xFFu),
                    (float)((packed >> 16u) & 0xFFu)
                ) * (1.0 / 255.0);
                return half4(rgb, 1.0);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 pos = _Positions[IN.instanceID];
                float3 worldPos = IN.positionOS.xyz * _Scale + pos;

                OUT.positionHCS = TransformWorldToHClip(worldPos);
                OUT.color = UnpackColor(_Colors[IN.instanceID]);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                return IN.color;
            }
            ENDHLSL
        }
    }
}