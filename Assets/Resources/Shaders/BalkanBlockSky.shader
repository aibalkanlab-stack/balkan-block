Shader "BalkanBlock/ProceduralSky"
{
    Properties
    {
        _TopColor ("Top Color", Color) = (0.055, 0.115, 0.18, 1)
        _HorizonColor ("Horizon Color", Color) = (0.48, 0.60, 0.66, 1)
        _GroundColor ("Ground Color", Color) = (0.12, 0.15, 0.16, 1)
        _SunColor ("Sun Color", Color) = (1.0, 0.82, 0.54, 1)
        _SunDirection ("Sun Direction", Vector) = (0.4, 0.6, -0.5, 0)
        _SunSize ("Sun Size", Range(0.001, 0.1)) = 0.018
        _HazeDensity ("Haze Density", Range(0.0, 1.0)) = 0.34
    }

    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off
        Fog { Mode Off }

        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 2.0
            #include "UnityCG.cginc"

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 position : SV_POSITION;
                float3 direction : TEXCOORD0;
            };

            fixed4 _TopColor;
            fixed4 _HorizonColor;
            fixed4 _GroundColor;
            fixed4 _SunColor;
            fixed4 _SunDirection;
            float _SunSize;
            float _HazeDensity;

            v2f vert(appdata input)
            {
                v2f output;
                float3 worldPosition = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.direction = normalize(worldPosition - _WorldSpaceCameraPos);
                output.position = UnityWorldToClipPos(float4(worldPosition, 1.0));
                return output;
            }

            fixed4 frag(v2f input) : SV_Target
            {
                float3 direction = normalize(input.direction);
                float height = direction.y;
                float upperBlend = pow(saturate(height), 0.55);
                float lowerBlend = 1.0 - smoothstep(-0.22, 0.02, height);
                float3 sky = lerp(_HorizonColor.rgb, _TopColor.rgb, upperBlend);
                sky = lerp(sky, _GroundColor.rgb, lowerBlend);

                float horizon = pow(1.0 - saturate(abs(height)), 5.0);
                sky = lerp(sky, _HorizonColor.rgb, horizon * _HazeDensity);

                float sunDot = saturate(dot(direction, normalize(_SunDirection.xyz)));
                float sunCore = smoothstep(1.0 - _SunSize, 1.0 - _SunSize * 0.35, sunDot);
                float sunGlow = pow(sunDot, 96.0) * 0.32;
                sky += _SunColor.rgb * (sunCore * 1.4 + sunGlow);
                return fixed4(sky, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
