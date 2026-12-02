Shader "Hidden/CodeWalker/UnityWorld"
{
    Properties
    {
        _MainTex ("Diffuse", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" }
        CGINCLUDE
        #include "UnityCG.cginc"
        float3 _CodeWalkerShadowOrigin, _CodeWalkerShadowRight, _CodeWalkerShadowUp, _CodeWalkerShadowDepth;
        float3 _CodeWalkerFarShadowOrigin, _CodeWalkerFarShadowRight, _CodeWalkerFarShadowUp, _CodeWalkerFarShadowDepth;
        float3 ShadowSpace(float3 world)
        {
            float3 offset = world - _CodeWalkerShadowOrigin;
            return float3(dot(offset, _CodeWalkerShadowRight), dot(offset, _CodeWalkerShadowUp),
                dot(offset, _CodeWalkerShadowDepth));
        }
        struct OverlayVertex
        {
            float4 position : SV_POSITION;
            float4 color : COLOR;
        };
        OverlayVertex VertOverlay(float4 position : POSITION, float4 color : COLOR)
        {
            OverlayVertex output;
            output.position = UnityObjectToClipPos(position);
            output.color = color;
            return output;
        }
        float4 FragOverlay(OverlayVertex input) : SV_Target { return input.color; }
            sampler2D _MainTex;
            sampler2D _DiffuseOverlay, _WorldTintPalette;
            float _DiffuseOverlayEnabled, _WorldTintMode, _WorldTintRow;
            sampler2D _WorldNormalMap;
            sampler2D _WorldSpecularMap;
            float _WorldSpecularEnabled;
            float4 _WorldMaterialResponse;
            float3 _WorldSpecularMask, _CodeWalkerWorldEye;
            int _CodeWalkerLocalLightCount;
            int _CodeWalkerLightCellStride;
            struct LocalLight
            {
                float4 positionRadius, colourFalloff, directionOuter, shape;
            };
            StructuredBuffer<LocalLight> _CodeWalkerLocalLights;
            StructuredBuffer<int> _CodeWalkerLocalLightCells;
            float4 _CodeWalkerLightGrid;
            float _WorldNormalEncoding;
            sampler2D _CodeWalkerShadowMap;
            float _CodeWalkerShadows;
            sampler2D _Terrain0, _Terrain1, _Terrain2, _Terrain3, _TerrainMask;
            sampler2D _TerrainNormal0, _TerrainNormal1, _TerrainNormal2, _TerrainNormal3;
            float _TerrainBlend, _TerrainMaskEnabled, _TerrainNormalEnabled;
            float _Cutout;
            float _WorldEmission, _WorldAlphaMode;
            float _WorldWaterTexture, _WorldWaterShaderMode;
            float _WorldWindDeformation;
            float _WorldAnimUvEnabled;
            float4 _WorldAnimUv0, _WorldAnimUv1;
            float _WorldSkinBoneCount;
            float4x4 _WorldSkinBones[256];
            float4 _CodeWalkerWind;
            float _GrassTintEnabled;
            float _WorldDistanceMap;
            float4 _WorldTreeNormal, _WorldTreeParams;
            float3 _SunDirection;
            float3 _SunColour, _AmbientLight, _AmbientNaturalUp, _AmbientNaturalDown;
            float _CodeWalkerNativeHdr;
            float3 _AmbientArtificialUp, _AmbientArtificialDown;
            UNITY_INSTANCING_BUFFER_START(Grass)
                UNITY_DEFINE_INSTANCED_PROP(float4, _GrassTint)
            UNITY_INSTANCING_BUFFER_END(Grass)

            struct Output
            {
                float4 position : SV_POSITION;
                float3 normal : TEXCOORD0;
                float2 uv : TEXCOORD1;
                float2 maskUv : TEXCOORD2;
                float4 weights : TEXCOORD3;
                float3 tint : TEXCOORD4;
                float3 world : TEXCOORD5;
                float4 tangent : TEXCOORD6;
                float4 vertexLighting : TEXCOORD7;
            };

            struct WorldInput
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 tangent : TANGENT;
                float2 uv : TEXCOORD0;
                float2 maskUv : TEXCOORD1;
                float4 weights : TEXCOORD2;
                float4 vertexLighting : TEXCOORD3;
                float4 skinWeights : TEXCOORD4;
                float4 skinIndices : TEXCOORD5;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float3 WorldSurfacePosition(float4 vertex, float3 vertexColour)
            {
                float3 position = mul(unity_ObjectToWorld, vertex).xyz;
                if (_WorldWindDeformation > 0.5)
                {
                    float phase = abs(vertexColour.g) * 6.283185;
                    float2 horizontal = sin(_CodeWalkerWind.z + phase) * vertexColour.r * _CodeWalkerWind.x;
                    float vertical = sin(_CodeWalkerWind.w + phase) * vertexColour.b * _CodeWalkerWind.y;
                    position += float3(horizontal.x, vertical, horizontal.y);
                }
                return position;
            }

            bool TryGetSkinMatrix(float4 weights, float4 indices, out float4x4 skin)
            {
                skin = 0;
                if (_WorldSkinBoneCount < 1 || indices.z >= 255 || dot(weights, 1) < 0.001) return false;
                uint4 i = (uint4)clamp(indices, 0, _WorldSkinBoneCount - 1);
                skin = _WorldSkinBones[i.x] * weights.x + _WorldSkinBones[i.y] * weights.y
                    + _WorldSkinBones[i.z] * weights.z + _WorldSkinBones[i.w] * weights.w;
                return true;
            }

            Output Vert(WorldInput input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Output output;
                float4x4 skin;
                if (TryGetSkinMatrix(input.skinWeights, input.skinIndices, skin))
                {
                    input.vertex.xyz = mul(skin, input.vertex).xyz;
                    input.normal = mul((float3x3)skin, input.normal);
                    input.tangent.xyz = mul((float3x3)skin, input.tangent.xyz);
                }
                output.world = WorldSurfacePosition(input.vertex, input.vertexLighting.rgb);
                output.position = UnityWorldToClipPos(output.world);
                output.normal = UnityObjectToWorldNormal(input.normal);
                output.tangent = float4(UnityObjectToWorldDir(input.tangent.xyz), input.tangent.w);
                float3 uv = float3(input.uv, 1);
                output.uv = _WorldAnimUvEnabled > 0.5 ? float2(dot(_WorldAnimUv0.xyz, uv), dot(_WorldAnimUv1.xyz, uv)) : input.uv;
                output.maskUv = input.maskUv;
                output.weights = input.weights;
                output.vertexLighting = input.vertexLighting;
                output.tint = 1;
                if (_WorldTreeNormal.w > 0.5)
                {
                    float3 scale = float3(length(unity_ObjectToWorld._m00_m10_m20),
                        length(unity_ObjectToWorld._m01_m11_m21), length(unity_ObjectToWorld._m02_m12_m22));
                    output.world = mul(unity_ObjectToWorld, float4(input.vertex.xyz / max(scale, 0.001), 1)).xyz;
                    float3 direction = normalize(output.world - _CodeWalkerWorldEye);
                    float3 side = normalize(cross(_WorldTreeNormal.xyz, direction));
                    float2 corner = _WorldTreeParams.xy * (0.5 - input.uv) * input.weights.xy;
                    output.world += side * corner.x + _WorldTreeNormal.xyz * corner.y;
                    output.position = UnityWorldToClipPos(output.world);
                    output.normal = normalize(_CodeWalkerWorldEye - output.world);
                    output.uv = input.maskUv;
                    output.vertexLighting = float4(1, 0, 0, 1);
                }
                #ifdef UNITY_INSTANCING_ENABLED
                    output.tint = lerp(1, UNITY_ACCESS_INSTANCED_PROP(Grass, _GrassTint).rgb, _GrassTintEnabled);
                    if (_GrassTintEnabled > 0.5)
                    {
                        output.normal = input.normal;
                        output.tangent = input.tangent;
                    }
                #endif
                return output;
            }

            sampler2D _CodeWalkerFarShadowMap;

            float SampleShadowMap(sampler2D shadowMap, float3 light, float bias)
            {
                if (max(abs(light.x), abs(light.y)) > 0.99 || light.z <= 0 || light.z >= 1) return 1;
                float2 uv = light.xy * 0.5 + 0.5;
                #if UNITY_UV_STARTS_AT_TOP
                    uv.y = 1 - uv.y;
                #endif
                const float tap = 0.5 / 1024;
                float depth = light.z - bias;
                float lightCount = step(depth, tex2D(shadowMap, uv + float2(-tap, -tap)).r)
                    + step(depth, tex2D(shadowMap, uv + float2(-tap, tap)).r)
                    + step(depth, tex2D(shadowMap, uv + float2(tap, -tap)).r)
                    + step(depth, tex2D(shadowMap, uv + float2(tap, tap)).r);
                return lightCount * 0.25;
            }

            float ShadowCoverage(float3 light)
            {
                return (1 - smoothstep(0.87, 0.99, max(abs(light.x), abs(light.y)))) *
                    smoothstep(0, 0.03, light.z) * (1 - smoothstep(0.97, 1, light.z));
            }

            float GetWorldShadow(float3 world, float3 normal)
            {
                if (_CodeWalkerShadows < 0.5) return 1;
                float3 nearLight = ShadowSpace(world + normal * 0.55);
                float nearCoverage = ShadowCoverage(nearLight);
                if (nearCoverage >= 1) return SampleShadowMap(_CodeWalkerShadowMap, nearLight, 0.00055);
                float3 offset = world + normal * 1.5 - _CodeWalkerFarShadowOrigin;
                float3 farLight = float3(dot(offset, _CodeWalkerFarShadowRight), dot(offset, _CodeWalkerFarShadowUp),
                    dot(offset, _CodeWalkerFarShadowDepth));
                float farShadow = lerp(1, SampleShadowMap(_CodeWalkerFarShadowMap, farLight, 0.00055),
                    ShadowCoverage(farLight));
                return lerp(farShadow, SampleShadowMap(_CodeWalkerShadowMap, nearLight, 0.00055), nearCoverage);
            }

            float4 Frag(Output input) : SV_Target
            {
                float4 diffuse = tex2D(_MainTex, input.uv);
                float3 tintValue = 1;
                if (_DiffuseOverlayEnabled > 0.5)
                {
                    float4 overlay = tex2D(_DiffuseOverlay, input.maskUv);
                    diffuse = lerp(diffuse, overlay, overlay.a);
                }
                if (_WorldTintMode > 0.5)
                {
                    float x = _WorldTintMode < 1.5 ? input.vertexLighting.z : input.vertexLighting.w;
                    float row = _WorldTintRow;
                    if (_WorldTintMode > 2.5)
                    {
                        x = (round(diffuse.a * 255.01) - 32) / 128;
                        row = 0.015625;
                        diffuse.a = 1;
                    }
                    tintValue = tex2D(_WorldTintPalette, float2(x, row)).rgb;
                }
                float2 terrainWeights = input.weights.xy;
                if (_TerrainBlend > 0.5)
                {
                    if (_TerrainMaskEnabled > 0.5 && abs(_TerrainBlend - 2) > 0.1)
                    {
                        float2 mask = tex2D(_TerrainMask, input.maskUv).bg;
                        terrainWeights = _TerrainBlend > 2.5 ? mask : lerp(mask, terrainWeights, input.weights.z);
                    }
                    float4 a = lerp(tex2D(_Terrain0, input.uv), tex2D(_Terrain1, input.uv), terrainWeights.x);
                    float4 b = lerp(tex2D(_Terrain2, input.uv), tex2D(_Terrain3, input.uv), terrainWeights.x);
                    diffuse = lerp(a, b, terrainWeights.y);
                }
                diffuse.rgb *= tintValue;
                if (_WorldDistanceMap > 0.5)
                    diffuse = float4(diffuse.rgb * 2, dot(diffuse.rgb, float3(1, 1, 1)) - 1);
                if (_Cutout > 0.5) clip(diffuse.a - (_WorldTreeNormal.w > 0.5 ? 0.25 :
                    (_GrassTintEnabled > 0.5 ? 0.001 : 0.33)));
                float3 normal = normalize(input.normal);
                if ((_WorldNormalEncoding > 0.5 || _TerrainNormalEnabled > 0.5) && abs(input.tangent.w) > 0.1)
                {
                    float2 sampleNormal = tex2D(_WorldNormalMap, input.uv).rg;
                    if (_TerrainNormalEnabled > 0.5)
                    {
                        float2 a = lerp(tex2D(_TerrainNormal0, input.uv).rg, tex2D(_TerrainNormal1, input.uv).rg, terrainWeights.x);
                        float2 b = lerp(tex2D(_TerrainNormal2, input.uv).rg, tex2D(_TerrainNormal3, input.uv).rg, terrainWeights.x);
                        sampleNormal = lerp(a, b, terrainWeights.y);
                    }
                    float2 xy = sampleNormal * 2 - 1;
                    float3 tangent = normalize(input.tangent.xyz - normal * dot(normal, input.tangent.xyz));
                    float3 bitangent = cross(normal, tangent) * input.tangent.w;
                    float2 bump = xy * max(_WorldMaterialResponse.x, 0.001);
                    normal = normalize(tangent * bump.x + bitangent * bump.y + normal * sqrt(abs(1 - dot(xy, xy))));
                }
                float hemisphere = saturate(normal.y * 0.5 + 0.5);
                float3 ambient = _AmbientLight
                    + lerp(_AmbientNaturalUp, _AmbientNaturalDown, hemisphere) * input.vertexLighting.x
                    + lerp(_AmbientArtificialUp, _AmbientArtificialDown, hemisphere) * input.vertexLighting.y;
                float shadow = GetWorldShadow(input.world, normal);
                float3 sun = normalize(_SunDirection);
                float3 direct = _SunColour * saturate(dot(normal, sun)) * shadow;
                float4 surfaceSpecular = _WorldSpecularEnabled > 0.5 ? tex2D(_WorldSpecularMap, input.uv) : 0.1;
                surfaceSpecular.rg *= surfaceSpecular.rg;
                float specularStrength = _WorldTreeNormal.w > 0.5 ? 0 :
                    saturate(sqrt(max(0, _WorldMaterialResponse.y * dot(surfaceSpecular.rgb, _WorldSpecularMask))));
                float3 reflection = reflect(normalize(input.world - _CodeWalkerWorldEye), normal);
                float3 specular = _SunColour * (0.00006 * (exp(saturate(dot(reflection, sun)) * 10) - 1) *
                    specularStrength) * shadow;
                int2 cell = (int2)floor((input.world.xz - _CodeWalkerLightGrid.xy) / max(1, _CodeWalkerLightGrid.z));
                int gridWidth = (int)_CodeWalkerLightGrid.w;
                if (_CodeWalkerLocalLightCount > 0 && all(cell >= 0) && all(cell < gridWidth))
                {
                    int bucket = (cell.x + cell.y * gridWidth) * _CodeWalkerLightCellStride;
                    int count = _CodeWalkerLocalLightCells[bucket];
                    [loop] for (int i = 0; i < count; i++)
                    {
                        LocalLight light = _CodeWalkerLocalLights[_CodeWalkerLocalLightCells[bucket + 1 + i]];
                        float3 toLight = light.positionRadius.xyz - input.world;
                        float radius = light.positionRadius.w;
                        float4 cone = light.directionOuter;
                        if (light.shape.y > 0)
                            toLight -= cone.xyz * clamp(dot(toLight, cone.xyz), -light.shape.y, light.shape.y);
                        float distanceSquared = dot(toLight, toLight);
                        if (distanceSquared >= radius * radius) continue;
                        float distance = sqrt(max(distanceSquared, 0.01));
                        float relativeDistance = distance / radius;
                        float attenuation = saturate((1 - relativeDistance) /
                            (1 + relativeDistance * relativeDistance * light.colourFalloff.w));
                        if (cone.w > 0)
                            attenuation *= saturate((cone.w - acos(clamp(dot(-toLight / distance, cone.xyz), -1, 1))) /
                                max(0.001, cone.w - light.shape.x));
                        float3 direction = toLight / distance;
                        float diffuseLight = saturate(dot(normal, direction)) * attenuation;
                        direct += light.colourFalloff.rgb * diffuseLight;
                        if (diffuseLight > 0 && specularStrength > 0)
                            specular += light.colourFalloff.rgb * (0.00006 * (exp(saturate(dot(reflection, direction)) * 10) - 1) *
                                specularStrength) * attenuation;
                    }
                }
                float3 lit = diffuse.rgb * input.tint * (ambient + direct + _WorldEmission) + specular;
                float daylight = saturate(_SunDirection.y * 3) * (1 - _CodeWalkerNativeHdr);
                float alpha = _WorldAlphaMode > 0.5 ? saturate(diffuse.a) * input.weights.w : 1;
                if (_GrassTintEnabled > 0.5)
                {
                    alpha = saturate(diffuse.a * (_WorldDistanceMap > 0.5 ? 1 : 7)) * input.weights.w;
                    clip(alpha - 0.001);
                }
                return float4(lit * lerp(1, float3(0.93, 0.90, 0.79), daylight), alpha);
            }

            float4 FragWaterGeometry(Output input) : SV_Target
            {
                float4 colour = _WorldWaterTexture > 0.5 ? tex2D(_MainTex, input.uv) : float4(0.1, 0.18, 0.25, 0.8);
                if (_WorldWaterShaderMode > 1.5) colour.a *= colour.r * input.vertexLighting.r;
                else if (_WorldWaterShaderMode > 0.5) colour.a *= input.vertexLighting.g;
                clip(colour.a - 0.001);
                float3 normal = normalize(input.normal);
                if (_WorldNormalEncoding > 0.5 && abs(input.tangent.w) > 0.1)
                {
                    float2 bump = tex2D(_WorldNormalMap, input.uv).rg * 2 - 1;
                    float3 tangent = normalize(input.tangent.xyz - normal * dot(normal, input.tangent.xyz));
                    float3 bitangent = cross(normal, tangent) * input.tangent.w;
                    normal = normalize(tangent * bump.x * 0.5 + bitangent * bump.y * 0.5 + normal * sqrt(abs(1 - dot(bump, bump))));
                }
                float3 sun = normalize(_SunDirection);
                float3 directLight = _SunColour * GetWorldShadow(input.world, normal);
                float3 ambient = _AmbientLight + lerp(_AmbientNaturalUp, _AmbientNaturalDown, normal.y * 0.5 + 0.5);
                float3 reflection = reflect(normalize(input.world - _CodeWalkerWorldEye), normal);
                float highlight = (exp(saturate(dot(reflection, sun)) * 10) - 1) * 0.00006;
                return float4(colour.rgb * (ambient + directLight * saturate(dot(normal, sun))) + directLight * highlight,
                    saturate(colour.a));
            }
        ENDCG
        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            #pragma multi_compile_instancing
            ENDCG
        }
        Pass
        {
            Cull Back
            ZWrite Off
            ZTest Always
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertSky
            #pragma fragment FragSky
            float4 _SkyEast, _SkyWest, _SkyHorizon, _SkyZenith, _SkyTransition, _SkyZenithBlend;
            float _SkyAzimuthBlend, _SkyIntensity;
            float3 _SkySunDirection, _SkySunColour;
            float4 _SkySunMie;

            struct SkyOutput
            {
                float4 position : SV_POSITION;
                float3 direction : TEXCOORD0;
                float3 gradient : TEXCOORD1;
            };

            SkyOutput VertSky(float4 position : POSITION)
            {
                SkyOutput output;
                output.position = UnityObjectToClipPos(position);
                output.direction = position.xyz;
                float3 ray = normalize(position.xyz);
                float elevation = abs(ray.y);
                float azimuth = sqrt(saturate(0.5 - ray.x * 0.5));
                float split = clamp(_SkyAzimuthBlend, 0.001, 0.999);
                float3 horizon = azimuth < split
                    ? lerp(_SkyEast.rgb, _SkyHorizon.rgb, azimuth / split)
                    : lerp(_SkyHorizon.rgb, _SkyWest.rgb, (azimuth - split) / (1 - split));
                float start = max(_SkyZenithBlend.x, 0.001);
                float3 middle = lerp(horizon, _SkyTransition.rgb, lerp(_SkyZenithBlend.y, _SkyZenithBlend.z, azimuth));
                float top = saturate((elevation - start) / max((1 - start) * _SkyZenithBlend.w, 0.001));
                output.gradient = elevation < start ? lerp(horizon, middle, elevation / start)
                    : lerp(middle, _SkyZenith.rgb, top);
                return output;
            }

            float4 FragSky(SkyOutput input) : SV_Target
            {
                float3 ray = normalize(input.direction);
                float sunAngle = dot(ray, _SkySunDirection);
                float phase = pow(max(0.00001, abs(_SkySunMie.y - sunAngle * _SkySunMie.x)), 1.5);
                float scattering = saturate((1 + sunAngle * sunAngle) * _SkySunMie.z / phase);
                float3 radiance = lerp(input.gradient * _SkyIntensity, _SkySunColour * _SkySunMie.w, scattering);
                return float4(_CodeWalkerNativeHdr > 0.5 ? radiance : saturate(radiance), 1);
            }
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex VertWater
            #pragma fragment FragWater
            #include "UnityCG.cginc"
            float3 _WaterViewer, _WaterSky;
            float _CodeWalkerWaterTime;
            float3 _WaterSunColour, _WaterAmbientColour, _WaterNaturalUp, _WaterNaturalDown;
            float _WaterBumpsReady, _WaterFogReady;
            sampler2D _WaterBump, _WaterBumpSecond, _WaterFog;

            struct WaterInput
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
            };

            struct WaterOutput
            {
                float4 position : SV_POSITION;
                float3 world : TEXCOORD0;
                float alpha : TEXCOORD1;
            };

            WaterOutput VertWater(WaterInput input)
            {
                WaterOutput output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.world = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.alpha = input.color.a;
                return output;
            }

            float4 FragWater(WaterOutput input) : SV_Target
            {
                float2 p = input.world.xz;
                float a = dot(p, float2(0.19, 0.11)) + _CodeWalkerWaterTime * 1.4;
                float b = dot(p, float2(-0.23, 0.32)) - _CodeWalkerWaterTime * 1.9;
                float fadeA = 1 - smoothstep(0.4, 2.0, fwidth(a));
                float fadeB = 1 - smoothstep(0.4, 2.0, fwidth(b));
                float3 normal = normalize(float3(0.09 * cos(a) * fadeA + 0.04 * sin(b) * fadeB,
                    1, 0.08 * cos(b) * fadeB + 0.03 * sin(a) * fadeA));
                if (_WaterBumpsReady > 0.5)
                {
                    float2 phases = frac((_CodeWalkerWaterTime * 2 + float2(0, 2)) * 0.25) * 4;
                    float2 envelope = min(phases, 4 - phases) * 0.25;
                    float2 flow = float2(0.02, 0.03) * 2.1;
                    float2 uvA = (p - flow * phases.x * 0.5) * 0.046;
                    float2 uvB = (p - flow * phases.y * 0.5) * 0.046 + 1.15;
                    float2 waveA = tex2D(_WaterBump, uvA).rg + (tex2D(_WaterBumpSecond, uvA).rg - 0.5) * length(flow);
                    float2 waveB = tex2D(_WaterBump, uvB).rg + (tex2D(_WaterBumpSecond, uvB).rg - 0.5) * length(flow);
                    float2 ripple = ((waveA - 0.5) * envelope.x + (waveB - 0.5) * envelope.y) * 9 * input.alpha;
                    normal = normalize(float3(ripple.x, 1, ripple.y));
                }
                float3 view = normalize(_WaterViewer - input.world);
                float reflectance = pow(1 - saturate(dot(view, normal)), 4);
                float3 sun = normalize(_SunDirection);
                float reflectedSun = saturate(dot(reflect(-view, normal), sun));
                float glint = (exp(reflectedSun * 10) - 1) * 0.00006 * 4.2;
                float2 mapUv = saturate((p + 4000) / float2(8500, 12000));
                mapUv.y = 1 - mapUv.y;
                float3 albedo = _WaterFogReady > 0.5 ? tex2D(_WaterFog, mapUv).rgb : float3(0.12, 0.31, 0.33);
                if (_CodeWalkerNativeHdr > 0.5 && sun.y > 0.1)
                {
                    float sunVisibility = GetWorldShadow(input.world, normal);
                    float3 ambient = _WaterAmbientColour + lerp(_WaterNaturalUp, _WaterNaturalDown, normal.y * 0.5 + 0.5);
                    float3 light = _WaterSunColour * sunVisibility;
                    float3 radiance = albedo * (ambient + light * saturate(dot(normal, sun))) * 1.21;
                    float specularLuminance = dot(light, float3(0.299, 0.587, 0.114));
                    // The source writes sqrt(42) into an eight-bit UNorm specular channel.
                    float reflection = glint / 4.2 * 0.55 * exp(2 * (1 - reflectedSun));
                    radiance += specularLuminance * float3(1.08, 1.04, 0.83) * reflection;
                    return float4(radiance, _WaterFogReady > 0.5 ? 0.75 : 0.8);
                }
                float3 water = albedo * (_WaterAmbientColour + _WaterSunColour * saturate(dot(normal, sun)));
                water = lerp(water, _WaterSky, reflectance * 0.27);
                float daylight = saturate(sun.y * 3);
                float3 exposedWater = pow(saturate(water), 0.58) * float3(1.11, 1.06, 0.93);
                water = lerp(water, exposedWater, daylight);
                float3 reflected = _WaterSunColour * glint;
                reflected = reflected / (1 + reflected * 1.06) * float3(1.13, 1.07, 0.81);
                return float4(water + reflected, _WaterFogReady > 0.5 ? 0.98 : 0.86);
            }
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            CGPROGRAM
            #pragma vertex VertLine
            #pragma fragment FragLine
            #include "UnityCG.cginc"
            float4 VertLine(float4 position : POSITION) : SV_POSITION { return UnityObjectToClipPos(position); }
            float4 FragLine() : SV_Target { return float4(1, 0.72, 0.05, 1); }
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            Offset -1, -1
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex VertOverlay
            #pragma fragment FragOverlay
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex VertOverlay
            #pragma fragment FragOverlay
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma vertex VertShadow
            #pragma fragment FragShadow
            #pragma target 4.5
            struct ShadowOutput
            {
                float4 position : SV_POSITION;
                float depth : TEXCOORD0;
                float2 uv : TEXCOORD1;
            };
            ShadowOutput VertShadow(float4 vertex : POSITION, float2 uv : TEXCOORD0,
                float4 vertexLighting : TEXCOORD3, float4 skinWeights : TEXCOORD4, float4 skinIndices : TEXCOORD5)
            {
                ShadowOutput output;
                float4x4 skin;
                if (TryGetSkinMatrix(skinWeights, skinIndices, skin)) vertex.xyz = mul(skin, vertex).xyz;
                float3 light = ShadowSpace(WorldSurfacePosition(vertex, vertexLighting.rgb));
                #if defined(UNITY_REVERSED_Z)
                    float depth = 1 - light.z;
                #else
                    float depth = light.z;
                #endif
                output.position = float4(light.xy, depth, 1);
                output.depth = light.z;
                output.uv = uv;
                return output;
            }
            float4 FragShadow(ShadowOutput input) : SV_Target
            {
                if (_Cutout > 0.5)
                {
                    float4 texel = tex2D(_MainTex, input.uv);
                    float alpha = _WorldDistanceMap > 0.5 ? dot(texel.rgb, float3(1, 1, 1)) - 1 : texel.a;
                    clip(alpha - 0.33);
                }
                return input.depth;
            }
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend One One
            CGPROGRAM
            #pragma vertex VertCorona
            #pragma fragment FragCorona
            float3 _CoronaViewer, _CoronaRight, _CoronaUp;
            struct CoronaOutput
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 light : TEXCOORD1;
            };
            CoronaOutput VertCorona(float4 vertex : POSITION, float2 uv : TEXCOORD0, float4 color : COLOR)
            {
                CoronaOutput output;
                float distanceToLight = length(vertex.xyz - _CoronaViewer);
                float scale = clamp(distanceToLight * 0.00155, 0.5, 11);
                vertex.xyz += (_CoronaRight * uv.x + _CoronaUp * uv.y) * scale;
                output.position = UnityObjectToClipPos(vertex);
                output.uv = uv;
                output.light = color.rgb * lerp(0.50, 1.15, color.a) * smoothstep(35, 150, distanceToLight);
                return output;
            }
            float4 FragCorona(CoronaOutput input) : SV_Target
            {
                float radial = saturate(1 - dot(input.uv, input.uv));
                return float4(input.light * radial * radial, 0);
            }
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            Offset -1, -1
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            ENDCG
        }
        Pass
        {
            Cull Back
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma target 4.5
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma vertex VertCloud
            #pragma fragment FragCloud
            sampler2D _CloudDensity;
            float4 _CloudColour;
            struct CloudVertex
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float opacity : TEXCOORD1;
            };
            CloudVertex VertCloud(float4 position : POSITION, float2 uv : TEXCOORD0, float4 weights : TEXCOORD2)
            {
                CloudVertex output;
                output.position = UnityObjectToClipPos(position);
                output.uv = uv;
                output.opacity = weights.w;
                return output;
            }
            float4 FragCloud(CloudVertex input) : SV_Target
            {
                float density = tex2D(_CloudDensity, input.uv).g;
                return float4(_CloudColour.rgb, saturate((1 - density) * input.opacity));
            }
            ENDCG
        }
        Pass
        {
            Cull Back
            ZTest Always
            ZWrite Off
            Blend One One
            CGPROGRAM
            #pragma vertex VertStars
            #pragma fragment FragStars
            sampler2D _SkyStarField;
            float _SkyStarIntensity;
            struct StarVertex
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
            };
            StarVertex VertStars(float4 position : POSITION, float2 uv : TEXCOORD1)
            {
                StarVertex output;
                output.position = UnityObjectToClipPos(position);
                output.uv = uv * 12;
                return output;
            }
            float4 FragStars(StarVertex input) : SV_Target
            {
                float3 stars = saturate(tex2D(_SkyStarField, input.uv).rgb * 2 - 0.1) * _SkyStarIntensity;
                return float4(stars, 0);
            }
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite On
            AlphaToMask On
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            CGPROGRAM
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma vertex Vert
            #pragma fragment Frag
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment FragWaterGeometry
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha, Zero One
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment FragWaterGeometry
            ENDCG
        }
        Pass
        {
            Cull Off
            ZWrite On
            CGPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Frag
            ENDCG
        }
        Pass
        {
            Cull Off
            ZTest Always
            ZWrite Off
            Blend SrcAlpha OneMinusSrcAlpha
            CGPROGRAM
            #pragma target 3.5
            #pragma vertex VertMoon
            #pragma fragment FragMoon
            sampler2D _MoonTex;
            float4 _MoonColour;
            struct MoonVertex
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
            };
            MoonVertex VertMoon(uint vertex : SV_VertexID)
            {
                const float2 corners[6] = {float2(-1,-1), float2(1,-1), float2(-1,1),
                    float2(-1,1), float2(1,-1), float2(1,1)};
                float2 p = corners[vertex];
                MoonVertex output;
                output.position = UnityObjectToClipPos(float4(p, 0, 1));
                output.uv = p * float2(0.5, -0.5) + 0.5;
                return output;
            }
            float4 FragMoon(MoonVertex input) : SV_Target
            {
                float2 p = input.uv * 2 - 1;
                clip(1 - dot(p, p));
                float4 moon = tex2D(_MoonTex, input.uv);
                return float4(moon.rgb * _MoonColour.rgb, moon.a);
            }
            ENDCG
        }
    }
}
