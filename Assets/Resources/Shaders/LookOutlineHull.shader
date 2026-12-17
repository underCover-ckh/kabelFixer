Shader "Hidden/KabelFixer/LookOutlineHull" {
    Properties {
        _OutlineColor ("Outline Color", Color) = (1, 0.88, 0.25, 1)
        _OutlineWidth ("Outline Width", Range(0, 10)) = 3
        _UseSmoothNormal ("Use Smooth Normal (UV3)", Float) = 0
    }

    SubShader {
        Tags {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
            "DisableBatching" = "True"
        }

        Pass {
            Name "OutlineHull"
            Tags { "LightMode" = "SRPDefaultUnlit" }

            Cull Front
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _OutlineColor;
                float _OutlineWidth;
                float _UseSmoothNormal;
            CBUFFER_END

            struct Attributes {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float3 smoothNormal : TEXCOORD3;
            };

            struct Varyings {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
            };

            Varyings vert(Attributes input) {
                Varyings output;

                float3 normalOS = input.normalOS;
                if (_UseSmoothNormal > 0.5 && any(input.smoothNormal)) {
                    normalOS = input.smoothNormal;
                }

                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                float3 normalWS = TransformObjectToWorldNormal(normalOS);

                float3 positionVS = TransformWorldToView(positionWS);
                float3 normalVS = TransformWorldToViewDir(normalWS, true);

                // Lebar ikut jarak kamera (sama seperti QuickOutline) agar outline
                // tetap terlihat wajar baik dekat maupun jauh dari kamera.
                float offset = max(-positionVS.z, 0.0) * _OutlineWidth * 0.001;
                positionVS += normalVS * offset;

                output.positionCS = TransformWViewToHClip(positionVS);
                output.color = _OutlineColor;
                return output;
            }

            half4 frag(Varyings input) : SV_Target {
                return input.color;
            }
            ENDHLSL
        }
    }

    Fallback Off
}
