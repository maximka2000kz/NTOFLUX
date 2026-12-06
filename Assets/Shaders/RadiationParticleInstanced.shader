Shader "RadiationSim/ParticleInstanced"
{
    Properties
    {
        _BaseColor ("Base Color", Color) = (0.2, 0.9, 1.0, 1.0)
        _EmissionColor ("Emission Color", Color) = (0.3, 1.0, 1.0, 1.0)
        _GlowIntensity ("Glow Intensity", Float) = 2.8
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Blend SrcAlpha One
        ZWrite Off
        Cull Back

        Pass
        {
            Name "ParticleInstancedForward"
            Tags { "LightMode"="UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionHCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 viewDirWS : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            CBUFFER_START(UnityPerMaterial)
                float _GlowIntensity;
            CBUFFER_END

            UNITY_INSTANCING_BUFFER_START(Props)
                UNITY_DEFINE_INSTANCED_PROP(half4, _BaseColor)
                UNITY_DEFINE_INSTANCED_PROP(half4, _EmissionColor)
            UNITY_INSTANCING_BUFFER_END(Props)

            Varyings vert(Attributes IN)
            {
                Varyings OUT;
                UNITY_SETUP_INSTANCE_ID(IN);
                UNITY_TRANSFER_INSTANCE_ID(IN, OUT);

                float3 posWS = TransformObjectToWorld(IN.positionOS.xyz);
                OUT.positionHCS = TransformWorldToHClip(posWS);
                OUT.normalWS = TransformObjectToWorldNormal(IN.normalOS);
                OUT.viewDirWS = GetWorldSpaceNormalizeViewDir(posWS);
                return OUT;
            }

            half4 frag(Varyings IN) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(IN);
                half4 baseCol = UNITY_ACCESS_INSTANCED_PROP(Props, _BaseColor);
                half4 emitCol = UNITY_ACCESS_INSTANCED_PROP(Props, _EmissionColor);

                float ndotv = saturate(dot(normalize(IN.normalWS), normalize(IN.viewDirWS)));
                float core = pow(max(ndotv, 1e-4), 1.2);
                float inv = 1.0 - ndotv;
                float rim = inv * inv;
                half3 rgb = baseCol.rgb * (0.55 + core * 0.75) + emitCol.rgb * (_GlowIntensity * (0.45 + core * 0.65 + rim * 0.4));
                return half4(rgb, baseCol.a);
            }
            ENDHLSL
        }
    }
}
