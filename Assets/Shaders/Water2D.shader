Shader "Crimson48/Water2D"
{
    Properties
    {
        [Header(Palette)]
        _ShallowColor ("Shallow Color (RGBA)", Color) = (0.20, 0.70, 0.78, 0.72)
        _DeepColor ("Deep Color (RGBA)", Color) = (0.02, 0.14, 0.24, 0.94)
        _FoamColor ("Foam / Surface Line Color", Color) = (0.80, 0.98, 1.0, 0.95)
        _DepthFade ("Depth Fade Length (UV)", Range(0.02, 1)) = 0.55

        [Header(Animated Surface)]
        _SurfaceLevel ("Still Waterline (UV.y)", Range(0.5, 1)) = 0.88
        _WaveAmplitude ("Wave Amplitude (UV)", Range(0, 0.1)) = 0.022
        _WaveFrequency ("Wave Frequency (radians per world unit)", Float) = 3.4
        _WaveSpeed ("Wave Speed", Float) = 1.25
        _WaveDetail ("Secondary Wave Amount", Range(0, 1)) = 0.5
        _EdgeSoftness ("Waterline Edge Softness (UV)", Range(0.0001, 0.05)) = 0.006
        _SurfaceLineWidth ("Surface Line Width (UV)", Range(0.001, 0.08)) = 0.02
        _SurfaceLineStrength ("Surface Line Strength", Range(0, 1)) = 0.85

        [Header(Planar Reflection)]
        _ReflectionStrength ("Reflection Strength", Range(0, 1)) = 0.48
        _ReflectionTint ("Reflection Tint", Color) = (0.78, 0.96, 1.0, 1)
        _ReflectionDistort ("Reflection Distortion", Range(0, 0.1)) = 0.026

        [Header(Caustics)]
        _CausticStrength ("Caustic Strength", Range(0, 1)) = 0.22
        _CausticScale ("Caustic Scale", Float) = 4.5

        [Header(Interactive Ripple)]
        [NoScaleOffset] _RippleTex ("Ripple Height (created by Water2DInteractive)", 2D) = "gray" {}
        _RippleAmplitude ("Ripple Height in UV", Range(0, 0.1)) = 0.08
        _RippleFoam ("Ripple Highlight", Range(0, 1)) = 0.8
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Blend SrcAlpha OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            Name "Water2D"
            Tags { "LightMode" = "Universal2D" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            // This texture is a GLOBAL texture, set by Water2DReflection.
            // Do not add it to Properties: a material default would override the global value.
            TEXTURE2D(_WaterReflectionTex);
            SAMPLER(sampler_WaterReflectionTex);
            float _WaterReflectionAvailable;

            TEXTURE2D(_RippleTex);
            SAMPLER(sampler_RippleTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _ShallowColor;
                float4 _DeepColor;
                float4 _FoamColor;
                float4 _ReflectionTint;
                float _DepthFade;
                float _SurfaceLevel;
                float _WaveAmplitude;
                float _WaveFrequency;
                float _WaveSpeed;
                float _WaveDetail;
                float _EdgeSoftness;
                float _SurfaceLineWidth;
                float _SurfaceLineStrength;
                float _ReflectionStrength;
                float _ReflectionDistort;
                float _CausticStrength;
                float _CausticScale;
                float _RippleAmplitude;
                float _RippleFoam;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
                float4 screenPos : TEXCOORD1;
                float3 worldPos : TEXCOORD2;
            };

            float DecodeRipple(float r)
            {
                return (r - 0.5) * 2.0;
            }

            float SampleRipple(float u)
            {
                return DecodeRipple(SAMPLE_TEXTURE2D(_RippleTex, sampler_RippleTex, float2(u, 0.5)).r);
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                VertexPositionInputs pos = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = pos.positionCS;
                o.worldPos = pos.positionWS;
                o.uv = v.uv;
                o.color = v.color;
                o.screenPos = ComputeScreenPos(pos.positionCS);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = _Time.y;
                float x = i.worldPos.x;

                // CPU ripple field. "gray" means neutral -> 0.
                float rippleH = SampleRipple(i.uv.x);
                float rippleL = SampleRipple(i.uv.x - 0.008);
                float rippleR = SampleRipple(i.uv.x + 0.008);

                // Two long travelling waves plus the interactive height field.
                float phase = x * _WaveFrequency - t * _WaveSpeed;
                float phase2 = x * _WaveFrequency * 1.73 - t * _WaveSpeed * 1.37 + 1.1;
                float wave = (sin(phase) + _WaveDetail * 0.55 * sin(phase2)) * _WaveAmplitude;
                float surfaceUV = _SurfaceLevel + wave + rippleH * _RippleAmplitude;

                // d > 0 is below the waterline.
                float d = surfaceUV - i.uv.y;
                if (d < 0.0)
                    discard;

                float bodyMask = smoothstep(0.0, _EdgeSoftness, d);
                float depthT = saturate(d / max(_DepthFade, 0.0001));

                float3 col = lerp(_ShallowColor.rgb, _DeepColor.rgb, depthT);
                float alpha = lerp(_ShallowColor.a, _DeepColor.a, depthT) * bodyMask;

                // 1. Reflection (mirror camera texture). Screen Y is flipped because the
                //    reflection camera looks from the mirrored position without being flipped.
                if (_ReflectionStrength > 0.001 && _WaterReflectionAvailable > 0.5)
                {
                    float screenU = i.screenPos.x / i.screenPos.w;
                    float screenV = i.screenPos.y / i.screenPos.w;

                    float tilt = cos(phase) + _WaveDetail * cos(phase2);
                    float distortX = (tilt * _WaveAmplitude * 15.0
                                      + (rippleR - rippleL) * _RippleAmplitude * 4.0
                                      + rippleH * _RippleAmplitude * 2.0) * _ReflectionDistort;
                    float distortY = cos(phase2) * _WaveAmplitude * _ReflectionDistort * 4.0;

                    float2 reflUV = float2(screenU + distortX, 1.0 - screenV + distortY);
                    float3 reflected = SAMPLE_TEXTURE2D(_WaterReflectionTex, sampler_WaterReflectionTex, saturate(reflUV)).rgb;

                    float reflMask = _ReflectionStrength * smoothstep(0.0, 0.02, d);
                    col = lerp(col, reflected * _ReflectionTint.rgb, reflMask);
                }

                // 2. Stylised moving caustic lines inside the body.
                if (_CausticStrength > 0.001)
                {
                    float c1 = sin(x * _CausticScale + d * _CausticScale * 7.0
                                   + sin(d * 19.0 + t * 1.7) * 1.8 + t * 1.1);
                    float c2 = sin(x * _CausticScale * 1.63 - d * _CausticScale * 5.0
                                   + sin(d * 13.0 - t * 1.3) * 1.5 - t * 0.8);
                    float caustic = pow(saturate(1.0 - abs(c1 + c2) * 0.5), 6.0);
                    float causticMask = smoothstep(0.015, 0.18, d) * depthT;
                    col += _FoamColor.rgb * (caustic * _CausticStrength * causticMask);
                }

                // 3. Bright surface line, plus extra highlight on raised ripple crests.
                float line = saturate(1.0 - d / max(_SurfaceLineWidth, 0.0001));
                line = line * line;
                line += saturate(rippleH) * _RippleFoam * saturate(1.0 - d / max(_SurfaceLineWidth * 2.5, 0.0001));

                float foamMix = saturate(line * _SurfaceLineStrength * _FoamColor.a);
                col = lerp(col, _FoamColor.rgb, foamMix);
                alpha = max(alpha, foamMix * bodyMask);

                // SpriteRenderer color is usually white; it still allows a tint.
                col *= i.color.rgb;
                alpha *= i.color.a;

                return half4(col, alpha);
            }
            ENDHLSL
        }
    }

    Fallback Off
}
