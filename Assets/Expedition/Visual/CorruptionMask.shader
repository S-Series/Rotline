// Draws corruption and purified land from a mask texture with one texel per logic cell.
// R: corruption (0 = clean, 0.55–1 = corrupted, by remaining strength). G: purified land. B: purified fade.
// The mask is sampled bilinearly on a finer, snapped pixel grid and thresholded, so cells merge into soft pixel blobs.
Shader "Rotline/CorruptionMask"
{
    Properties
    {
        [NoScaleOffset] _MaskTex ("Mask", 2D) = "black" {}
        _CorruptionColor ("Corruption", Color) = (0.42, 0.13, 0.55, 0.85)
        _CorruptionEdgeColor ("Corruption edge", Color) = (0.78, 0.35, 0.95, 0.95)
        _PurifiedColor ("Purified", Color) = (0.55, 1, 0.6, 0.45)
        _PixelsPerCell ("Visual pixels per logic cell", Range(1, 16)) = 4
        _EdgeWidth ("Edge width", Range(0, 0.3)) = 0.08
        _Wobble ("Edge wobble", Range(0, 0.3)) = 0.1
        _WobbleSpeed ("Wobble speed", Range(0, 4)) = 0.6
    }

    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vertex
            #pragma fragment Fragment
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; };

            TEXTURE2D(_MaskTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MaskTex_TexelSize;
                half4 _CorruptionColor;
                half4 _CorruptionEdgeColor;
                half4 _PurifiedColor;
                float _PixelsPerCell;
                float _EdgeWidth;
                float _Wobble;
                float _WobbleSpeed;
            CBUFFER_END

            Varyings Vertex(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.uv = input.uv;
                return output;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            half4 Fragment(Varyings input) : SV_Target
            {
                // Snap to the visual pixel grid, then read the cell mask between cell centers.
                float2 pixel = floor(input.uv * _MaskTex_TexelSize.zw * _PixelsPerCell) + 0.5;
                float2 uv = pixel / (_MaskTex_TexelSize.zw * _PixelsPerCell);
                half4 mask = SAMPLE_TEXTURE2D(_MaskTex, sampler_LinearClamp, uv);
                float wobble = (Noise(pixel * 0.35 + _Time.y * _WobbleSpeed) - 0.5) * _Wobble;

                float corruption = mask.r + wobble;
                half4 color = half4(0, 0, 0, 0);
                if (mask.g + wobble * 0.5 > 0.5) color = half4(_PurifiedColor.rgb, _PurifiedColor.a * saturate(mask.b / max(mask.g, 0.001)));
                if (corruption > 0.5)
                {
                    half4 body = corruption < 0.5 + _EdgeWidth ? _CorruptionEdgeColor : _CorruptionColor;
                    // Weakened corruption thins out toward the edge color.
                    body.a *= lerp(0.55, 1, saturate((mask.r - 0.55) / 0.45));
                    color = body;
                }
                return color;
            }
            ENDHLSL
        }
    }
}
