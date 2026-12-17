Shader "Custom/InstancedAgent"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.2, 0.8, 1.0, 1.0)
        _Scale ("Agent Scale", Float) = 0.5
        _ColorMode ("Color Mode", Int) = 0
        _MaxSpeed ("Max Speed", Float) = 5.0
        _HalfArena ("Half Arena", Float) = 100.0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }

        Pass
        {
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
                half4 color : COLOR;
            };

            StructuredBuffer<float3> _Positions;
            StructuredBuffer<float3> _Velocities;

            float4 _BaseColor;
            float _Scale;
            int _ColorMode;
            float _MaxSpeed;
            float _HalfArena;


            float3 HsvToRgb(float3 c)
            {
                float4 K = float4(1.0, 2.0 / 3.0, 1.0 / 3.0, 3.0);
                float3 p = abs(frac(c.xxx + K.xyz) * 6.0 - K.www);
                return c.z * lerp(K.xxx, saturate(p - K.xxx), c.y);
            }

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                float3 pos = _Positions[IN.instanceID];
                float3 vel = _Velocities[IN.instanceID];

                float3 worldPos = IN.positionOS.xyz * _Scale + pos;
                OUT.positionHCS = TransformWorldToHClip(worldPos);

                float3 finalColor = _BaseColor.rgb;

                if (_ColorMode == 1)
                {
                    // Speed (blue = slow -> red = fast)
                    float speed01 = saturate(length(vel) / max(_MaxSpeed, 0.001));
                    finalColor = lerp(float3(0.1, 0.3, 1.0), float3(1.0, 0.2, 0.1), speed01);
                }
                else if (_ColorMode == 2)
                {
                    // Direction XZ (red = +X, green = +Z)
                    float angle = atan2(vel.z, vel.x);
                    float hue = (angle + PI) / (2.0 * PI);
                    finalColor = HsvToRgb(float3(hue, 0.85, 1.0));
                }
                else if (_ColorMode == 3)
                {
                    // normalized position in the arena (red = +X, green = +Z)
                    float2 uv = (pos.xz + _HalfArena) / (_HalfArena * 2.0);
                    finalColor = float3(saturate(uv.x), saturate(uv.y), 0.4);
                }
                else if (_ColorMode == 4)
                {
                    // Random color
                    uint seed = IN.instanceID * 747796405u + 2891336453u;
                    seed = (seed ^ (seed >> 16)) * 2246822519u;
                    seed = (seed ^ (seed >> 13)) * 3266489917u;
                    seed = seed ^ (seed >> 16);
                    float r = ((seed & 0xFF) / 255.0);
                    float g = (((seed >> 8) & 0xFF) / 255.0);
                    float b = (((seed >> 16) & 0xFF) / 255.0);
                    finalColor = float3(r, g, b);
                }

                OUT.color = half4(finalColor, 1.0);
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