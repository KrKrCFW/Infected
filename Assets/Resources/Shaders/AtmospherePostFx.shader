Shader "Hidden/Infected/AtmospherePostFx"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "white" {}
        _Saturation ("Saturation", Range(0, 1.5)) = 0.80
        _Contrast ("Contrast", Range(0.5, 1.5)) = 1.10
        _Tint ("Tint", Color) = (1.0, 0.98, 0.96, 1)
        _ShadowTint ("Shadow Tint", Color) = (0.86, 0.92, 1.02, 1)
        _MidtoneTint ("Midtone Tint", Color) = (0.97, 0.99, 1.00, 1)
        _HighlightTint ("Highlight Tint", Color) = (1.00, 0.985, 0.96, 1)
        _BloomThreshold ("Bloom Threshold", Range(0, 2)) = 0.62
        _BloomIntensity ("Bloom Intensity", Range(0, 2)) = 0.42
        _BloomRadius ("Bloom Radius", Range(0, 16)) = 5
        _HighlightLift ("Highlight Lift", Range(0, 2)) = 0.30
        _LiftRadius ("Lift Radius", Range(0, 1)) = 0.16
        _VignetteIntensity ("Vignette Intensity", Range(0, 1)) = 0.46
        _VignetteInner ("Vignette Inner", Range(0, 1.4)) = 0.52
        _VignetteBoost ("Vignette Boost", Range(0, 1)) = 0
        _Aberration ("Chromatic Aberration", Range(0, 0.02)) = 0.0028
        _GrainIntensity ("Film Grain", Range(0, 0.2)) = 0.045
    }

    SubShader
    {
        Cull Off
        ZWrite Off
        ZTest Always

        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            fixed _Saturation;
            fixed _Contrast;
            fixed4 _Tint;
            fixed4 _ShadowTint;
            fixed4 _MidtoneTint;
            fixed4 _HighlightTint;
            float _BloomThreshold;
            float _BloomIntensity;
            float _BloomRadius;
            float _HighlightLift;
            float _LiftRadius;
            fixed _VignetteIntensity;
            fixed _VignetteInner;
            fixed _VignetteBoost;
            float _Aberration;
            float _GrainIntensity;

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float3 BrightTap(float2 uv)
            {
                float3 c = tex2D(_MainTex, uv).rgb;
                return max(c - _BloomThreshold, 0.0);
            }

            // Soft radial glow added around bright sources so light pools into the corridor darkness.
            float LiftTap(float2 uv)
            {
                float c = Luminance(tex2D(_MainTex, uv).rgb);
                return max(c - _BloomThreshold * 0.92, 0.0);
            }

            fixed4 frag(v2f_img i) : SV_Target
            {
                // Edge-weighted chromatic split: centre stays crisp, horror dread creeps at the rim.
                float2 fromCentre = (i.uv - 0.5) * 2.0;
                float rim = dot(fromCentre, fromCentre);
                float2 split = fromCentre * _Aberration * rim;
                float srcR = tex2D(_MainTex, i.uv + split).r;
                float srcG = tex2D(_MainTex, i.uv).g;
                float srcB = tex2D(_MainTex, i.uv - split).b;
                fixed4 src = fixed4(srcR, srcG, srcB, 1.0);

                // Cheap single-pass bright pass: nine rotated screen-space taps around the pixel.
                float2 tx = _MainTex_TexelSize.xy * _BloomRadius;
                float3 bloom = BrightTap(i.uv);
                bloom += BrightTap(i.uv + float2(tx.x, 0.0));
                bloom += BrightTap(i.uv + float2(-tx.x, 0.0));
                bloom += BrightTap(i.uv + float2(0.0, tx.y));
                bloom += BrightTap(i.uv + float2(0.0, -tx.y));
                bloom += BrightTap(i.uv + float2(tx.x, tx.y) * 0.7071);
                bloom += BrightTap(i.uv + float2(-tx.x, tx.y) * 0.7071);
                bloom += BrightTap(i.uv + float2(tx.x, -tx.y) * 0.7071);
                bloom += BrightTap(i.uv + float2(-tx.x, -tx.y) * 0.7071);
                bloom *= (1.0 / 9.0);

                // Broad soft highlight lift: a wide, low-amplitude glow around the same brights.
                float2 lx = _MainTex_TexelSize.xy * (_BloomRadius * _LiftRadius * 3.0);
                float lift = LiftTap(i.uv);
                lift += LiftTap(i.uv + float2(lx.x, 0.0));
                lift += LiftTap(i.uv + float2(-lx.x, 0.0));
                lift += LiftTap(i.uv + float2(0.0, lx.y));
                lift += LiftTap(i.uv + float2(0.0, -lx.y));
                lift += LiftTap(i.uv + float2(lx.x, lx.y) * 0.7071);
                lift += LiftTap(i.uv + float2(-lx.x, lx.y) * 0.7071);
                lift += LiftTap(i.uv + float2(lx.x, -lx.y) * 0.7071);
                lift += LiftTap(i.uv + float2(-lx.x, -lx.y) * 0.7071);
                lift *= (1.0 / 9.0) * _HighlightLift;

                float3 color = src.rgb + bloom * _BloomIntensity + lift;

                // Desaturated, slightly cool/warm graded dark-horror palette with a three-band grade:
                // shadows pull blue/cool, midtones stay near-neutral muted, highlights keep a bare warmth.
                float lum = dot(color, float3(0.2126, 0.7152, 0.0722));
                color = lerp(float3(lum, lum, lum), color, _Saturation);
                color = (color - 0.5) * _Contrast + 0.5;

                float3 band = saturate(color);
                float shadows = 1.0 - saturate(band * 2.5);
                float highlights = saturate(band * 2.5 - 1.0);
                float midtones = saturate(1.0 - shadows - highlights);
                color *= _ShadowTint.rgb * shadows + _MidtoneTint.rgb * midtones + _HighlightTint.rgb * highlights;
                color *= _Tint.rgb;

                // Soft lens vignette; distance is normalised so corners hit 1.414. _VignetteBoost drags the
                // inner radius inward as risk/night rise so the frame tightens for dread.
                float dist = length((i.uv - 0.5) * 2.0);
                float inner = _VignetteInner - _VignetteBoost * 0.12;
                float vig = smoothstep(inner, 1.15, dist);
                color *= 1.0 - vig * (_VignetteIntensity + _VignetteBoost * 0.18);

                // Animated monochrome film grain scaled by remaining light (dark areas stay clean-ish).
                float grain = Hash21(i.uv * _ScreenParams.xy * 0.7 + frac(_Time.y) * 91.7) - 0.5;
                float luma = dot(color, float3(0.2126, 0.7152, 0.0722));
                color += grain * _GrainIntensity * saturate(0.25 + luma);

                return fixed4(saturate(max(color, 0.0)), src.a);
            }
            ENDCG
        }
    }
    Fallback Off
}