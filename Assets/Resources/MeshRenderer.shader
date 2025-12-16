Shader "ClayCraft/MeshRenderer"
{
    Properties
    {
        _MainTex ("Base (RGB)", 2D) = "white" {}
        _Albedo ("Albedo Color", Color) = (1, 1, 1, 1)
        _ColorMask ("Color Mask (R)", 2D) = "white" {}
        _BumpMap ("Normal Map", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Range(0,2)) = 1.0
        _AlphaMap ("Alpha Map", 2D) = "white" {}
        _Metallic ("Metallic", Range(0,1)) = 0.0
        _Smoothness ("Base Smoothness", Range(0,1)) = 0.5

        // 粗糙度控制：法线噪声与强度
        _RoughnessTex ("Roughness Normal", 2D) = "bump" {}
        _RoughnessStrength ("Roughness Strength", Range(0,1)) = 0.6
        _RoughnessTiling ("Roughness Tiling", Vector) = (4, 4, 0, 0)

        // 湿润陶土质感参数
        [Header(Wet Clay Properties)]
        _WetAmount ("Wetness Amount", Range(0,1)) = 0.75
        _WetDarken ("Wet Darkening", Range(0,1)) = 0.45
        _WetSaturation ("Wet Saturation Boost", Range(0,2)) = 1.3
        _WetVariation ("Wet Variation Scale", Range(1,20)) = 8.0
        _SpecularHighlight ("Specular Highlight", Range(0,3)) = 0.85
        _SpecularSharpness ("Specular Sharpness", Range(1,50)) = 18.0
        _WetReflectivity ("Wet Reflectivity Boost", Range(0,1)) = 0.5
        _SubsurfaceColor ("Subsurface Tint", Color) = (0.92, 0.7, 0.55, 1)
        _SubsurfacePower ("Subsurface Power", Range(0.5,8)) = 3.5
        _SubsurfaceScale ("Subsurface Scale", Range(0,2)) = 0.4
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200
        Cull Off // 双面渲染

            // 使用 Surface Shader，整合 Standard 光照模型和全前向阴影
            CGPROGRAM
            #pragma surface surf Standard fullforwardshadows addshadow
            #pragma target 3.0

            sampler2D _MainTex;
            sampler2D _ColorMask;
            sampler2D _BumpMap;
            sampler2D _AlphaMap;
            sampler2D _RoughnessTex;
            fixed4 _Albedo;
            half _BumpScale;
            half _Metallic;
            half _Smoothness;
            half _RoughnessStrength;
            float4 _RoughnessTiling;

            // 湿润陶土参数
            half _WetAmount;
            half _WetDarken;
            half _WetSaturation;
            half _WetVariation;
            half _SpecularHighlight;
            half _SpecularSharpness;
            half _WetReflectivity;
            fixed4 _SubsurfaceColor;
            half _SubsurfacePower;
            half _SubsurfaceScale;

            struct Input
            {
                float2 uv_MainTex;
                float2 uv_ColorMask;
                float2 uv_BumpMap;
                float2 uv_AlphaMap;
                float2 uv_RoughnessTex;
                float3 viewDir;
                float3 worldNormal;
                INTERNAL_DATA
            };

            void surf (Input IN, inout SurfaceOutputStandard o)
            {
                // 采样主贴图
                fixed4 mainTexColor = tex2D(_MainTex, IN.uv_MainTex);
                
                // 采样颜色遮罩（R通道：白色=受Albedo影响，黑色=保持原色）
                fixed colorMask = tex2D(_ColorMask, IN.uv_ColorMask).r;
                
                // 根据贴图alpha混合：alpha=0(透明)显示材质原色_Albedo，alpha=1(不透明)显示贴图花纹
                // 同时支持ColorMask对材质色的调制
                fixed4 materialColor = _Albedo;
                fixed4 patternColor = mainTexColor;
                fixed4 baseColor = lerp(materialColor, lerp(patternColor, patternColor * _Albedo, colorMask), mainTexColor.a);
                
                // 采样Alpha贴图
                fixed alpha = tex2D(_AlphaMap, IN.uv_AlphaMap).r;

                // 采样法线贴图（主法线）
                float3 normalMap = UnpackNormal(tex2D(_BumpMap, IN.uv_BumpMap));
                normalMap.xy *= _BumpScale;
                
                // 粗糙法线：使用切线空间噪声增强双面细节
                float2 roughUV = IN.uv_RoughnessTex * _RoughnessTiling.xy;
                float3 roughNormal = UnpackNormal(tex2D(_RoughnessTex, roughUV));
                roughNormal = lerp(float3(0, 0, 1), roughNormal, _RoughnessStrength);
                
                // 混合法线贴图和粗糙度法线
                float3 combinedNormal = normalize(float3(
                    normalMap.xy + roughNormal.xy,
                    normalMap.z * roughNormal.z
                ));
                o.Normal = combinedNormal;

                // 使用切线空间法线的Z分量判断"朝上"（切线空间Z=表面法线方向）
                // 这样无论模型如何旋转，凹陷判断都是相对于模型表面固定的
                float upFacing = saturate(combinedNormal.z);

                // 获取世界空间法线（用于视角相关计算）
                float3 worldNormal = WorldNormalVector(IN, o.Normal);
                float3 viewDir = normalize(IN.viewDir);
                float NdotV = saturate(dot(worldNormal, viewDir));

                // 湿度变化噪声：模拟不均匀水分分布
                float2 wetNoiseUV = IN.uv_MainTex * _WetVariation;
                float wetNoise = tex2D(_RoughnessTex, wetNoiseUV).r;
                float localWet = saturate(_WetAmount + (wetNoise - 0.5) * 0.4);

                // 凹陷积水模拟：使用切线空间法线，确保效果固定在模型表面
                float cavityWet = lerp(localWet * 1.15, localWet * 0.75, upFacing * 0.5);
                cavityWet = saturate(cavityWet);

                // 湿润区域颜色调整：完全反转逻辑
                // 湿润时（cavityWet高）保持原色或略微提亮
                // 干燥时（cavityWet低）略微变暗
                float colorModifier = lerp(0.92, 1.0 + _WetDarken * 0.3, cavityWet);
                float3 wetColor = baseColor.rgb * colorModifier;

                // 饱和度提升：湿泥色彩更浓郁
                float luminance = dot(wetColor, float3(0.299, 0.587, 0.114));
                wetColor = lerp(wetColor, lerp(float3(luminance, luminance, luminance), wetColor, _WetSaturation), cavityWet);

                o.Albedo = wetColor;
                
                // 完全不使用Emission，避免任何自发光和视角相关的变化
                // 所有反光效果都通过PBR的Metallic和Smoothness实现
                o.Emission = float3(0, 0, 0);
                
                // 湿润时适度增加金属感（使用更低的系数避免过度反射暗色环境）
                float wetMetallic = saturate(_Metallic + _WetReflectivity * 1.2 * cavityWet);
                o.Metallic = lerp(_Metallic, wetMetallic, cavityWet);

                // 湿润区域光滑度显著提升（PBR会自动产生正确的镜面高光）
                // 增强湿润和釉面的高光效果
                float wetSmoothness = lerp(_Smoothness * 0.5, _Smoothness * 4.0 * _SpecularHighlight, cavityWet);
                
                // 水渍区域额外提升光滑度（模拟水膜的镜面特性）
                float waterFilmBoost = cavityWet * _WetReflectivity * 0.25;
                wetSmoothness = saturate(wetSmoothness + waterFilmBoost);
                
                float roughMod = _RoughnessStrength * (1.0 - cavityWet * 0.85);
                
                // 釉面高光增强：当_SpecularHighlight很高时，smoothness也要相应提升
                float glazeBoost = saturate((_SpecularHighlight - 1.0) / 2.0); // 当highlight>1时开始激活
                wetSmoothness = lerp(wetSmoothness, 0.96, glazeBoost * 0.75);
                
                o.Smoothness = lerp(wetSmoothness, 0.08, roughMod);
                
                // 应用Alpha贴图和主贴图的alpha通道
                o.Alpha = baseColor.a * alpha;
            }
            ENDCG
    }
    FallBack "Standard"
}