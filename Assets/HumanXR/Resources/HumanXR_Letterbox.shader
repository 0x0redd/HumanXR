// Aspect-preserving letterbox for the pose model input. Lives in Resources/ so it is always included in builds.
Shader "Hidden/HumanXR/Letterbox"
{
    Properties
    {
        _MainTex ("Texture", 2D) = "black" {}
        _ScaleOffset ("Scale (xy) Offset (zw)", Vector) = (1,1,0,0)
        _PadColor ("Pad colour", Color) = (0.447, 0.447, 0.447, 1)
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            CGPROGRAM
            #pragma vertex vert_img
            #pragma fragment frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;
            float4 _ScaleOffset;
            fixed4 _PadColor;

            fixed4 frag (v2f_img i) : SV_Target
            {
                float2 uv = i.uv * _ScaleOffset.xy + _ScaleOffset.zw;
                if (any(uv < 0.0) || any(uv > 1.0)) return _PadColor;
                fixed4 c = tex2D(_MainTex, uv);
                c.a = 1;
                return c;
            }
            ENDCG
        }
    }
}
