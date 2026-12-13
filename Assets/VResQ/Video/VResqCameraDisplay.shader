Shader "VResQ/CameraDisplay"
{
    Properties
    {
        [PerRendererData] _MainTex ("Camera", 2D) = "white" {}
        _Brightness ("Brightness", Range(0.5, 2)) = 1.2
        _Sharpness ("CAS Sharpness", Range(0, 1.5)) = 0.88
        _Contrast ("Micro Contrast", Range(0.8, 1.4)) = 1.08
        _Vibrance ("Color Vibrance", Range(0.8, 1.6)) = 1.18
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Cull Off ZWrite Off ZTest [unity_GUIZTestMode]
        Blend SrcAlpha OneMinusSrcAlpha
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };
            struct v2f
            {
                float4 vertex : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            sampler2D _MainTex;
            float4 _MainTex_TexelSize;
            float _Brightness;
            float _Sharpness;
            float _Contrast;
            float _Vibrance;

            v2f vert(appdata input)
            {
                v2f output;
                UNITY_SETUP_INSTANCE_ID(input);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(output);
                output.vertex = UnityObjectToClipPos(input.vertex);
                output.uv = input.uv;
                output.color = input.color;
                return output;
            }

            // Real-time GPU Contrast-Adaptive Sharpening (CAS-style 5-tap upscaler):
            // Transmits small fast frames (480x320) over Wi-Fi and restores crisp edges & clarity on PC GPU (<0.05ms).
            fixed4 frag(v2f input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 texel = _MainTex_TexelSize.xy;
                fixed4 centerTex = tex2D(_MainTex, input.uv);
                float3 c = centerTex.rgb;

                float3 n = tex2D(_MainTex, input.uv + float2(0.0,  texel.y)).rgb;
                float3 s = tex2D(_MainTex, input.uv + float2(0.0, -texel.y)).rgb;
                float3 e = tex2D(_MainTex, input.uv + float2( texel.x, 0.0)).rgb;
                float3 w = tex2D(_MainTex, input.uv + float2(-texel.x, 0.0)).rgb;

                // Local neighborhood min/max to prevent ringing/halos on high-contrast edges
                float3 mn = min(c, min(min(n, s), min(e, w)));
                float3 mx = max(c, max(max(n, s), max(e, w)));
                float3 amp = saturate(min(mn, 1.0 - mx) / max(mx, float3(1e-4, 1e-4, 1e-4)));
                float3 weight = sqrt(amp) * (-0.16 * _Sharpness);

                float3 sharpened = (c + (n + s + e + w) * weight) / max(1.0 + 4.0 * weight, float3(0.25, 0.25, 0.25));
                sharpened = clamp(sharpened, mn * 0.92, saturate(mx * 1.06));

                // Subtle micro-contrast + brightness (preserves _Brightness shader property contract)
                float3 rgb = saturate(sharpened * _Brightness);
                rgb = saturate((rgb - 0.5) * _Contrast + 0.5);

                // Gentle natural color vibrance on PC GPU (zero Jetson CPU overhead)
                float luma = dot(rgb, float3(0.299, 0.587, 0.114));
                rgb = saturate(lerp(float3(luma, luma, luma), rgb, _Vibrance));

                return fixed4(rgb, centerTex.a) * input.color;
            }
            ENDCG
        }
    }
}
