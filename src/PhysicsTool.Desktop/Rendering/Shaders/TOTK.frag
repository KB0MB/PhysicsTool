#version 330 core
// Adapted from Switch Toolbox BFRES_Totk.frag (GPL-3.0).
// Material routing is preserved; lighting uses PhysicsTool's viewport lights.

in vec2 f_raw_texcoord0;
in vec2 f_raw_texcoord1;
in vec2 f_raw_texcoord2;
in vec2 f_raw_texcoord3;
in vec3 normal;
in vec3 objectPosition;
in vec4 vertexColor;
in vec3 tangent;
in vec3 bitangent;

uniform sampler2D Texture0;
uniform sampler2D Texture1;
uniform sampler2D Texture2;
uniform sampler2D Texture3;
uniform sampler2D Texture4;
uniform sampler2D Texture5;
uniform sampler2D Texture6;
uniform sampler2D Texture7;
uniform int totkEyeGlintEnabled;

uniform int totkTextureCount;
uniform int totkTextureEnabled0;
uniform int totkTextureEnabled1;
uniform int totkTextureEnabled2;
uniform int totkTextureEnabled3;
uniform int totkTextureEnabled4;
uniform int totkTextureEnabled5;
uniform int totkTextureEnabled6;
uniform int totkTextureEnabled7;
uniform int totkTextureSrgb0;
uniform int totkTextureSrgb1;
uniform int totkTextureSrgb2;
uniform int totkTextureSrgb3;
uniform int totkTextureSrgb4;
uniform int totkTextureSrgb5;
uniform int totkTextureSrgb6;
uniform int totkTextureSrgb7;
uniform int totkTextureLuminance0;
uniform int totkTextureLuminance1;
uniform int totkTextureLuminance2;
uniform int totkTextureLuminance3;
uniform int totkTextureLuminance4;
uniform int totkTextureLuminance5;
uniform int totkTextureLuminance6;
uniform int totkTextureLuminance7;
uniform int totkTextureMapping0;
uniform int totkTextureMapping1;
uniform int totkTextureMapping2;
uniform int totkTextureMapping3;
uniform int totkTextureMapping4;
uniform int totkTextureMapping5;
uniform int totkTextureMapping6;
uniform int totkTextureMapping7;
uniform vec4 totkTextureChannels0;
uniform vec4 totkTextureChannels1;
uniform vec4 totkTextureChannels2;
uniform vec4 totkTextureChannels3;
uniform vec4 totkTextureChannels4;
uniform vec4 totkTextureChannels5;
uniform vec4 totkTextureChannels6;
uniform vec4 totkTextureChannels7;

uniform vec4 totkTextureSrt0;
uniform vec4 totkTextureSrt1;
uniform vec4 totkTextureSrt2;
uniform vec4 totkTextureSrt3;
uniform vec4 totkTextureSrt4;
uniform vec4 totkTextureSrt5;
uniform vec4 totkTextureSrt6;
uniform vec4 totkTextureSrt7;

uniform float totkTextureRotation0;
uniform float totkTextureRotation1;
uniform float totkTextureRotation2;
uniform float totkTextureRotation3;
uniform float totkTextureRotation4;
uniform float totkTextureRotation5;
uniform float totkTextureRotation6;
uniform float totkTextureRotation7;

uniform int totkAlbedoSource;
uniform int totkAlbedoOutput;
uniform int totkLayeredAlbedoSource;
uniform int totkCliffLayer;
uniform int totkBfresSrt, totkVertexCoverage, totkWaterPreview;
uniform int totkWhirlpool, totkMetalMap, totkInlayMask;
uniform int totkLamp, totkPaintedSurface;
uniform int totkKorok, totkLeafTransmission;
uniform int totkLightroot;
uniform int totkGloom, totkZonaite, totkLuminous;
uniform int ptUnderground, totkDepthsStructure, totkDepthsBeacon, totkYigaMark;
uniform int totkSpiritSurface;
uniform int totkLava, totkLavaTracks;
uniform float ptMaterialTime;
uniform int ptForestAffected, totkDekuTree, totkRoyalGlass, totkSoul;
uniform int totkImpactFoam, ptSoftFoam;
uniform int totkSkyCascade, totkTempleStone, ptIslandWater;
uniform int totkSkyFinish;
uniform int totkWindSurface;
uniform int totkDesertSurface, ptLightningTemple;
uniform float ptWaterline;
uniform sampler2D ptFoamDepth;
uniform vec2 ptFoamProjection;
uniform int ptGroundCoat;
uniform int totkFoamProxy, totkWarpAura;
uniform int ptShrineEffects;
uniform int totkSplashCoverage;
uniform int totkIceSheen, totkCascadeLayers, totkPoolWaves;
uniform int totkSludge, totkSludgeMask, totkSludgeFlowNormal;
uniform int totkLayerMode, totkLayerNormal, totkCliffHeightLayers;
uniform int totkEyeShadowSource, totkEyeShadowMono, totkWaterPlanePreview;
uniform int totkNormalSource;
uniform int totkSpecularSource;
uniform int totkMetalSource;
uniform int totkSpecularOutput;
uniform int totkMetalOutput;
uniform int totkEmissionSource;
uniform int totkSecondaryEmissionSource;
uniform int totkEmissionEnabled;
uniform int totkKeyCrystal;
uniform int totkEmissionIsMask;
uniform float totkEmissionStrength;
uniform int totkAoSource;
uniform int totkAoOutput;
uniform int totkTransparencySource;
uniform int totkTransparencyOutput;
uniform int totkMetalChannel;
uniform int totkSpecularChannel;
uniform int totkAoChannel;
uniform int totkTransparencyChannel;
uniform int totkMaterialBehavior;
uniform int totkAlphaTestEnabled;
uniform int totkAlphaTestFunc;
uniform int totkForceOpaqueOutput;

uniform float gsys_alpha_test_ref_value;
uniform int useNormalMap;
uniform int renderVertColor;
uniform int renderDiffuse;
uniform int renderSpecular;
uniform int renderFresnel;
uniform int colorOverride;
uniform vec3 uViewDirection;
uniform vec3 cameraPosition;
uniform int ptFieldLighting;
uniform float ptFieldAmbient, ptFieldSun;
#include "TotkFieldLight.glsl"
uniform vec3 specLightDirection;
uniform int totkHairSpecularEnabled;
uniform int totkHairSpecularOutput;
uniform int totkHairSpecularChannel;
uniform vec4 p_const_color0;
uniform vec4 p_const_color1;
uniform vec4 p_const_color2;
uniform vec4 p_const_color3;
uniform vec4 p_const_color4;
uniform vec4 p_const_color5;
uniform float p_const_value0;
uniform float p_const_value1;
uniform float p_const_value2;
uniform float p_const_value3;
uniform float p_const_value4;
uniform float p_const_value5;
uniform float p_const_value6;
uniform float p_const_value7;

#ifdef GL_ES
layout(location=0)
#endif
out vec4 fragColor;

vec3 SafeNormalize(vec3 value, vec3 fallback)
{
    float squaredLength = dot(value, value);
    return squaredLength > 1e-12 ? value * inversesqrt(squaredLength) : fallback;
}

vec2 SourceUv(int mapping)
{
    if (mapping == 11 && totkPoolWaves != 0)
        return objectPosition.xz;
    if (mapping == 1)
        return f_raw_texcoord1;
    if (mapping == 2)
        return f_raw_texcoord2;
    if (mapping == 3)
        return f_raw_texcoord3;
    if (mapping == 20)
        return SafeNormalize(normal, vec3(0.0, 0.0, 1.0)).xy * vec2(0.5, -0.5) + vec2(0.5);
    return f_raw_texcoord0;
}

vec2 TransformUv(vec2 uv, vec4 srt, float rotation)
{
    vec2 scaled = uv * srt.xy;
    float c = cos(rotation);
    float s = sin(rotation);
    vec2 rotated = vec2(
        c * scaled.x + s * scaled.y,
       -s * scaled.x + c * scaled.y);
    if (totkBfresSrt != 0)
        rotated = srt.xy * vec2(c*uv.x+s*uv.y, -s*uv.x+c*uv.y);
    return rotated + srt.zw;
}

vec2 TextureUv(int slot)
{
    if (slot == 0) return TransformUv(SourceUv(totkTextureMapping0), totkTextureSrt0, totkTextureRotation0);
    if (slot == 1) return TransformUv(SourceUv(totkTextureMapping1), totkTextureSrt1, totkTextureRotation1);
    if (slot == 2) return TransformUv(SourceUv(totkTextureMapping2), totkTextureSrt2, totkTextureRotation2);
    if (slot == 3) return TransformUv(SourceUv(totkTextureMapping3), totkTextureSrt3, totkTextureRotation3);
    if (slot == 4) return TransformUv(SourceUv(totkTextureMapping4), totkTextureSrt4, totkTextureRotation4);
    if (slot == 5) return TransformUv(SourceUv(totkTextureMapping5), totkTextureSrt5, totkTextureRotation5);
    if (slot == 6) return TransformUv(SourceUv(totkTextureMapping6), totkTextureSrt6, totkTextureRotation6);
    if (slot == 7) return TransformUv(SourceUv(totkTextureMapping7), totkTextureSrt7, totkTextureRotation7);
    return f_raw_texcoord0;
}

vec2 StaticTextureUv(int slot)
{
    if (slot == 0) return SourceUv(totkTextureMapping0);
    if (slot == 1) return SourceUv(totkTextureMapping1);
    if (slot == 2) return SourceUv(totkTextureMapping2);
    if (slot == 3) return SourceUv(totkTextureMapping3);
    if (slot == 4) return SourceUv(totkTextureMapping4);
    if (slot == 5) return SourceUv(totkTextureMapping5);
    if (slot == 6) return SourceUv(totkTextureMapping6);
    if (slot == 7) return SourceUv(totkTextureMapping7);
    return f_raw_texcoord0;
}
float TextureChannel(vec4 value, int channel)
{
    if (channel == 0) return value.r;
    if (channel == 1) return value.g;
    if (channel == 2) return value.b;
    if (channel == 3) return value.a;
    if (channel == 4) return 1.0;
    return 0.0;
}

vec4 MapTextureChannels(vec4 value, vec4 channels)
{
    return vec4(TextureChannel(value, int(channels.x)), TextureChannel(value, int(channels.y)),
                TextureChannel(value, int(channels.z)), TextureChannel(value, int(channels.w)));
}

bool TextureSlotEnabled(int slot)
{
    if (slot < 0 || slot >= totkTextureCount) return false;
    if (slot == 0) return totkTextureEnabled0 != 0;
    if (slot == 1) return totkTextureEnabled1 != 0;
    if (slot == 2) return totkTextureEnabled2 != 0;
    if (slot == 3) return totkTextureEnabled3 != 0;
    if (slot == 4) return totkTextureEnabled4 != 0;
    if (slot == 5) return totkTextureEnabled5 != 0;
    if (slot == 6) return totkTextureEnabled6 != 0;
    if (slot == 7) return totkTextureEnabled7 != 0;
    return false;
}

vec4 FetchTextureSlot(int slot)
{
    if (slot < 0 || slot >= totkTextureCount)
        return vec4(1.0);
    if (slot == 0 && totkTextureEnabled0 == 0) return vec4(1.0);
    if (slot == 1 && totkTextureEnabled1 == 0) return vec4(1.0);
    if (slot == 2 && totkTextureEnabled2 == 0) return vec4(1.0);
    if (slot == 3 && totkTextureEnabled3 == 0) return vec4(1.0);
    if (slot == 4 && totkTextureEnabled4 == 0) return vec4(1.0);
    if (slot == 5 && totkTextureEnabled5 == 0) return vec4(1.0);
    if (slot == 6 && totkTextureEnabled6 == 0) return vec4(1.0);
    if (slot == 7 && totkTextureEnabled7 == 0) return vec4(1.0);
    if (slot == 0) return MapTextureChannels(texture(Texture0, TextureUv(0)), totkTextureChannels0);
    if (slot == 1) return MapTextureChannels(texture(Texture1, TextureUv(1)), totkTextureChannels1);
    if (slot == 2) return MapTextureChannels(texture(Texture2, TextureUv(2)), totkTextureChannels2);
    if (slot == 3) return MapTextureChannels(texture(Texture3, TextureUv(3)), totkTextureChannels3);
    if (slot == 4) return MapTextureChannels(texture(Texture4, TextureUv(4)), totkTextureChannels4);
    if (slot == 5) return MapTextureChannels(texture(Texture5, TextureUv(5)), totkTextureChannels5);
    if (slot == 6) return MapTextureChannels(texture(Texture6, TextureUv(6)), totkTextureChannels6);
    if (slot == 7) return MapTextureChannels(texture(Texture7, TextureUv(7)), totkTextureChannels7);
    return vec4(1.0);
}

// Reuse samples to keep old Intel/AMD driver compilers from repeatedly
// expanding the sampler, UV, and channel-selection branches.
vec4 sampledTexture0;
vec4 sampledTexture1;
vec4 sampledTexture2;
vec4 sampledTexture3;
vec4 sampledTexture4;
vec4 sampledTexture5;
vec4 sampledTexture6;
vec4 sampledTexture7;

void PrepareTextureSamples()
{
    if (ptUnderground != 0 && totkDepthsStructure == 5) {
        // Excavation blocks are scaled along individual axes. Project the
        // stone in metres so narrow columns and tall walls share one scale.
        vec3 axis = abs(normal);
        axis *= axis;
        axis *= axis;
        axis /= max(dot(axis,vec3(1.)),.00001);
        vec3 p = objectPosition*.125;
        sampledTexture0 = texture(Texture0,p.zy)*axis.x + texture(Texture0,p.xz)*axis.y + texture(Texture0,p.xy)*axis.z;
    } else sampledTexture0 = FetchTextureSlot(0);
    sampledTexture1 = FetchTextureSlot(1);
    sampledTexture2 = FetchTextureSlot(2);
    sampledTexture3 = FetchTextureSlot(3);
    sampledTexture4 = FetchTextureSlot(4);
    sampledTexture5 = FetchTextureSlot(5);
    sampledTexture6 = FetchTextureSlot(6);
    sampledTexture7 = FetchTextureSlot(7);
}

vec4 SampleTextureSlot(int slot)
{
    if (slot == 0) return sampledTexture0;
    if (slot == 1) return sampledTexture1;
    if (slot == 2) return sampledTexture2;
    if (slot == 3) return sampledTexture3;
    if (slot == 4) return sampledTexture4;
    if (slot == 5) return sampledTexture5;
    if (slot == 6) return sampledTexture6;
    if (slot == 7) return sampledTexture7;
    return vec4(1.0);
}

vec4 SampleOutput(int outputId, int fallbackSlot)
{
    if (outputId >= 0 && outputId <= 7)
        return SampleTextureSlot(outputId);
    // Generated expression outputs are not sampler indices. Until an expression
    // is evaluated, use the material's semantic input (albedo, normal, etc.).
    if (outputId >= 200 && outputId <= 207)
        return fallbackSlot >= 0 ? SampleTextureSlot(fallbackSlot) : vec4(1.0);
    if (outputId == 300)
        return vec4(1.0);
    if (outputId == 400) return p_const_color0;
    if (outputId == 401) return p_const_color1;
    if (outputId == 402) return p_const_color2;
    if (outputId == 403) return p_const_color3;
    if (outputId == 404) return p_const_color4;
    if (outputId == 405) return p_const_color5;
    if (outputId == 500) return vec4(p_const_value0);
    if (outputId == 501) return vec4(p_const_value1);
    if (outputId == 502) return vec4(p_const_value2);
    if (outputId == 503) return vec4(p_const_value3);
    if (outputId == 504) return vec4(p_const_value4);
    if (outputId == 505) return vec4(p_const_value5);
    if (outputId == 506) return vec4(p_const_value6);
    if (outputId == 507) return vec4(p_const_value7);
    return fallbackSlot >= 0 ? SampleTextureSlot(fallbackSlot) : vec4(1.0);
}

float SelectChannel(vec4 value, int channel)
{
    if (channel == 10) return value.r;
    if (channel == 20) return value.g;
    if (channel == 30) return value.b;
    if (channel == 40 || channel == 41) return value.a;
    return value.r;
}

vec3 SrgbToLinear(vec3 value)
{
    bvec3 low = lessThanEqual(value, vec3(0.04045));
    vec3 lower = value / 12.92;
    vec3 upper = pow((value + 0.055) / 1.055, vec3(2.4));
    return mix(upper, lower, low);
}

vec3 LinearToSrgb(vec3 value)
{
    value = max(value, vec3(0.0));
    bvec3 low = lessThanEqual(value, vec3(0.0031308));
    vec3 lower = value * 12.92;
    vec3 upper = 1.055 * pow(value, vec3(1.0 / 2.4)) - 0.055;
    return mix(upper, lower, low);
}

vec3 TextureColorToLinear(vec3 color, int slot)
{
    // BC4 supplies one scalar. Expand it only for color consumers; raw masks,
    // normal inputs, channel-selected opacity and alpha keep their data values.
    int luminance = 0;
    if (slot == 0) luminance = totkTextureLuminance0;
    else if (slot == 1) luminance = totkTextureLuminance1;
    else if (slot == 2) luminance = totkTextureLuminance2;
    else if (slot == 3) luminance = totkTextureLuminance3;
    else if (slot == 4) luminance = totkTextureLuminance4;
    else if (slot == 5) luminance = totkTextureLuminance5;
    else if (slot == 6) luminance = totkTextureLuminance6;
    else if (slot == 7) luminance = totkTextureLuminance7;
    if (luminance == 1) color = color.rrr;
    int srgb = 0;
    if (slot == 0) srgb = totkTextureSrgb0;
    else if (slot == 1) srgb = totkTextureSrgb1;
    else if (slot == 2) srgb = totkTextureSrgb2;
    else if (slot == 3) srgb = totkTextureSrgb3;
    else if (slot == 4) srgb = totkTextureSrgb4;
    else if (slot == 5) srgb = totkTextureSrgb5;
    else if (slot == 6) srgb = totkTextureSrgb6;
    else if (slot == 7) srgb = totkTextureSrgb7;
    return srgb == 1 ? SrgbToLinear(color) : color;
}

vec4 SampleColorOutput(int outputId, int fallbackSlot)
{
    vec4 sampleValue = SampleOutput(outputId, fallbackSlot);
    // Shader constants are already linear; only texture colors need decoding.
    int slot = outputId >= 0 && outputId <= 7 ? outputId
        : outputId >= 300 && outputId <= 507 ? -1 : fallbackSlot;
    sampleValue.rgb = TextureColorToLinear(sampleValue.rgb, slot);
    return sampleValue;
}

float SoftDisc(vec2 uv, vec2 center, float radius, float feather)
{
    return 1.0 - smoothstep(radius - feather, radius, length(uv - center));
}

bool AlphaTestFails(float alpha)
{
    if (totkAlphaTestEnabled == 0)
        return false;
    if (totkAlphaTestFunc == 0) return alpha < gsys_alpha_test_ref_value;
    if (totkAlphaTestFunc == 1) return alpha <= gsys_alpha_test_ref_value;
    if (totkAlphaTestFunc == 2) return alpha != gsys_alpha_test_ref_value;
    if (totkAlphaTestFunc == 3) return alpha >= gsys_alpha_test_ref_value;
    if (totkAlphaTestFunc == 4) return alpha > gsys_alpha_test_ref_value;
    if (totkAlphaTestFunc == 5) return alpha == gsys_alpha_test_ref_value;
    if (totkAlphaTestFunc == 6) return true;
    return false;
}

vec3 FresnelPass(vec3 N, vec3 V)
{
    float nDotV = clamp(dot(N, V), 0.0, 1.0);
    float fresnel = 1.0 - nDotV;
    float center = 0.75;
    float smoothness = 0.015;
    fresnel = smoothstep(center - smoothness, center + smoothness, fresnel);
    return vec3(1.0, 1.0, 0.75) * fresnel * 0.2;
}

// Pool tiles share a world-space flow field. On falls, increasing V follows
// the sheet downhill. An animated BFRES translation already carries motion.
vec4 MoltenSurface()
{
    bool tile = totkLava == 4;
    bool pool = tile || totkLava == 1;
    float t = ptMaterialTime;
    vec2 p = pool ? objectPosition.xz : f_raw_texcoord0;
    vec2 normalUv = tile ? p*.005 : TransformUv(p,totkTextureSrt1,totkTextureRotation1);
    vec2 largeUv = tile ? p*.0025 : TransformUv(p,totkTextureSrt2,totkTextureRotation2);
    vec2 crustUv = tile ? p*.08 : TransformUv(p,totkTextureSrt3,totkTextureRotation3);
    vec2 foldUv = tile ? p*.02 : TransformUv(p,totkTextureSrt5,totkTextureRotation5);
    if ((totkLavaTracks & 2) == 0) normalUv.y -= t*(pool ? .005 : .015);
    if ((totkLavaTracks & 4) == 0) largeUv.y -= t*(pool ? .001 : .006);
    if ((totkLavaTracks & 8) == 0) crustUv.y -= t*(pool ? .016 : .12);
    if ((totkLavaTracks & 32) == 0) foldUv.y -= t*(pool ? .004 : .02);

    float drift = texture(Texture2,largeUv).r-.55;
    vec2 slope = texture(Texture1,normalUv+drift*.075).rg*2.-1.;
    float fold = texture(Texture2,foldUv+slope*.065).r;
    vec2 bend = slope*.14 + vec2(drift,fold-.55)*.19;
    if (!pool) bend.y *= .45;
    // Cross the fine crust with a slower, oblique sheet so repeated tiles
    // don't make a grid across an entire lake.
    vec2 eddy = mat2(.36,.21,-.21,.36)*crustUv + bend + vec2(.009*t,0.);
    float cooling = texture(Texture3,eddy).r;
    if (pool) {
        vec2 convection = texture(Texture1,mat2(.84,.55,-.55,.84)*normalUv*1.71).rg-.5;
        bend += .57*convection + .34*vec2(cooling-.45,fold-.5);
    } else if (totkLavaTracks == 0) {
        // The modular lip can stretch a sliver of UV space across an entire dam.
        crustUv = vec2(dot(objectPosition.xz,vec2(.063,.051)), -.046*objectPosition.y-.12*t);
    }
    float fissures = texture(Texture3,crustUv+bend).r;
    float heat = .62*fissures + .38*cooling + .23*(fold-.52) + .15*drift;
    float molten = smoothstep(.22,.64,heat);
    vec3 ramp = texture(Texture0,vec2(.5,.018+.678*molten)).rgb;
    vec3 rock = vec3(.115,.065,.062) * (.7+.55*cooling+.28*slope.y);
    vec3 surface = mix(rock,ramp,smoothstep(.19,.33,heat));
    float coverage = tile ? clamp(1.+f_raw_texcoord0.y,0.,1.) : clamp(vertexColor.a,0.,1.);
    if (totkLava == 3) coverage = smoothstep(.04,.96,coverage);
    if (coverage < .005) discard;
    if (totkEmissionEnabled == 0) surface *= .42;
    return vec4(surface,coverage);
}

void main()
{
    if (colorOverride == 1)
    {
        fragColor = vec4(1.0);
        return;
    }

    if (totkLava != 0) {
        fragColor = MoltenSurface();
        return;
    }
    PrepareTextureSamples();
    vec4 albedoSample = SampleColorOutput(totkAlbedoOutput, totkAlbedoSource);
    float layerWeight = 0.0;
    if(totkCliffLayer >= 0 && totkLayerMode != 0) {
        vec3 second=TextureColorToLinear(SampleTextureSlot(totkCliffLayer).rgb,totkCliffLayer);
        // Cliff RGB contains baked shade, not coverage. Keep the painted
        // alpha endpoints while letting surface relief break up the edge.
        float coverage = clamp(vertexColor.a,0.0,1.0);
        if (totkLayerMode == 1) {
            if (totkCliffHeightLayers != 0) {
                // Match the terrain blend. Vertex alpha paints the first layer.
                float hA = (totkCliffHeightLayers & 1) != 0 ? SampleTextureSlot(totkNormalSource).b : .5;
                float hB = (totkCliffHeightLayers & 2) != 0 ? SampleTextureSlot(totkLayerNormal).b : .5;
                float a = coverage * (.125 + hA);
                float b = (1.0 - coverage) * (.125 + hB);
                layerWeight = b / (a + b);
            } else {
                float heightA = dot(albedoSample.rgb,vec3(.299,.587,.114));
                float heightB = dot(second,vec3(.299,.587,.114));
                coverage += (heightB-heightA)*coverage*(1.0-coverage);
                layerWeight = 1.0-coverage;
            }
        } else if (totkLayerMode == 9) {
            // Keep paint endpoints stable. Fine gaps in the moss expose
            // the stone underneath, not the background behind the wall.
            float paint = totkSkyFinish == 3 ? 1. - coverage : coverage;
            float density = sampledTexture2.a;
            layerWeight = density * smoothstep(0.,1.,paint + (density-.5)*paint*(1.-paint));
        } else if (totkLayerMode == 8) {
            float erosion = sampledTexture3.b-sampledTexture1.b;
            layerWeight = smoothstep(.05,.95,coverage+erosion*coverage*(1.-coverage));
        } else if (totkLayerMode == 7) {
            // Wind ship snow is painted into the first half of the
            // vertex range, unlike the inverse moss weight on cliffs.
            layerWeight = smoothstep(.04,.86,sampledTexture2.a * clamp(1.75*coverage,0.,1.));
        } else if (totkLayerMode == 6) {
            // The second layer is a patchy withered moss atlas or an opaque
            // weathered wall. Preserve clean stone at zero paint.
            float density = sampledTexture2.a;
            layerWeight = smoothstep(.0,1.,coverage * (.55 + .65*density)) * density;
        } else if (totkLayerMode == 5) {
            // Signed vertex paint controls growth. The moss atlas alpha
            // breaks up its edge on UV1, without clipping the underlying bark.
            float up = smoothstep(-.15,.85,normal.y);
            float growth = smoothstep(-.35,.9,vertexColor.a + .42*up);
            float density = sampledTexture2.a;
            layerWeight = growth * smoothstep(.2,.95,density) * (.4+.45*up);
        } else if (totkLayerMode == 2) {
            layerWeight = (1.0-coverage) * sampledTexture2.a;
        } else if (totkLayerMode == 4) {
            layerWeight = smoothstep(0.0,1.0,coverage + (sampledTexture2.a-.5)*coverage*(1.0-coverage)) * sampledTexture2.a;
        } else {
            // The inlay atlas carries coverage; the tiled backing is opaque.
            layerWeight = (1.0-smoothstep(.05,.98,albedoSample.a))*sampledTexture2.a;
        }
        albedoSample.rgb=mix(albedoSample.rgb,second,layerWeight);
    }
    if (totkLayeredAlbedoSource >= 0)
    {
        vec4 layer = SampleTextureSlot(totkLayeredAlbedoSource);
        layer.rgb = TextureColorToLinear(layer.rgb, totkLayeredAlbedoSource);
        albedoSample.rgb = mix(albedoSample.rgb, layer.rgb, clamp(layer.a, 0.0, 1.0));
    }
    vec3 albedo = albedoSample.rgb;
    float sandRipple = 0.;
    if (totkDesertSurface == 1 && ptLightningTemple != 0) {
        // Wind combs follow the surface, not the camera. Fade ridges before
        // they become sub-pixel. Keep the authored UV grain on top.
        vec2 bed = objectPosition.xz + objectPosition.y*vec2(.48,-.37);
        float drift = sin(dot(bed,vec2(.89,-1.31)));
        float phase = dot(bed,vec2(4.9,9.2)) + 1.65*drift
            + .74*sin(dot(bed,vec2(2.62,.86))+drift) + sampledTexture1.b;
        sandRipple = sin(phase)*(1.-smoothstep(.45,2.5,fwidth(phase)));
        float grain = dot(sampledTexture0.rgb,vec3(.35,.48,.17));
        albedo = vec3(.63,.387,.158)*(.64+.58*grain+.042*sandRipple);
    }
    if (totkWindSurface == 3) {
        // MaterialAlb is a shared terrain sample, not the snow's RGB.
        float grain = sampledTexture0.r * .34 + sampledTexture1.b * .18;
        albedo = vec3(.46,.55,.67) * (.74 + grain);
    }
    if (totkLightroot == 1) {
        // Keep the fibrous relief of the packed root pattern. Only the
        // separate core material emits light, not the wrapping bark.
        vec3 fibre = SampleTextureSlot(0).rgb;
        float level = smoothstep(.08,.88,dot(fibre,vec3(.3,.5,.2)));
        albedo = mix(vec3(.025,.042,.036),vec3(.52,.44,.245),level);
    }
    if (totkKorok == 4) albedo = vec3(.001);
    if (totkKorok == 1) {
        // The pattern is a linear weight, not a grayscale color or opacity.
        float stripe = SampleTextureSlot(totkAlbedoSource).r;
        albedo = mix(p_const_color0.rgb, p_const_color1.rgb, stripe);
    }

    if (totkEyeShadowSource >= 0)
    {
        // The eye-shadow texture uses white as a transparent/neutral area.
        vec3 eyeShadow = TextureColorToLinear(
            SampleTextureSlot(totkEyeShadowSource).rgb, totkEyeShadowSource);
        albedo *= totkEyeShadowMono != 0 ? eyeShadow.rrr : eyeShadow;
    }

    if (renderVertColor == 1 && totkLayerMode < 5) {
        // Coral carries its pigment in vertex RGB over a grayscale atlas.
        // Cooled lava uses the same channels for baked crevice shade.
        if (totkPaintedSurface == 1)
            albedo *= max(vertexColor.rgb, vec3(0.0));
        else if (totkPaintedSurface == 2)
            albedo *= clamp(vertexColor.rgb,vec3(.2),vec3(1.25));
        else
            albedo *= mix(vec3(1.0), vertexColor.rgb, 0.15);
    }

    float wetness = .5;
    if (totkSludgeMask >= 0 && totkSludge != 0) {
        float noise = SampleTextureSlot(totkSludgeMask).r;
        wetness = smoothstep(.16,.84,noise);
        albedo *= mix(.82,1.48,wetness);
    }

    float alpha = albedoSample.a;
    if (totkTransparencyOutput >= 200 && totkTransparencyOutput < 300)
    {
        // An unevaluated expression is not the albedo's selected RGB channel.
        // Preserve authored base coverage until its procedural dissolve is modeled.
        alpha = albedoSample.a;
    }
    else if (totkTransparencySource >= 0 || totkTransparencyOutput >= 300)
        alpha = SelectChannel(
            SampleOutput(totkTransparencyOutput, totkTransparencySource),
            totkTransparencyChannel);
    // Foliage masks can be single-channel and the albedo may be fully opaque.
    if (totkMaterialBehavior == 105 && totkAlphaTestEnabled != 0 && totkTransparencySource >= 0)
        alpha = totkTransparencySource == totkAlbedoSource ? albedoSample.a :
            SelectChannel(SampleTextureSlot(totkTransparencySource),totkTransparencyChannel);
    if (totkSkyFinish == 4) alpha = SampleTextureSlot(totkTransparencySource).r;
    if (totkSkyFinish == 5) alpha = albedoSample.a;
    if (AlphaTestFails(alpha) || ((totkSkyFinish == 4 || totkSkyFinish == 5) && totkAlphaTestEnabled == 0 && alpha < .5))
        discard;
    if (totkVertexCoverage != 0 && totkLayerMode < 5) alpha = vertexColor.a;
    // Opaque field meshes use vertex alpha as paint. Only the ground
    // contact pass needs that weight in the framebuffer after the cutout.
    if (totkForceOpaqueOutput == 1 && ptGroundCoat == 0 &&
        (totkVertexCoverage == 0 || totkLayerMode >= 5 || (ptFieldLighting != 0 && totkMaterialBehavior == 0)))
        alpha = 1.0;
    if (totkWindSurface == 2)
        alpha = smoothstep(.02,.88,sampledTexture0.a * vertexColor.a);
    if (ptGroundCoat != 0) {
        // The painted band has hard 0/1 vertices. Keep both edges fixed and
        // let MaterialCmb relief vary the transition between them.
        float h = SampleTextureSlot(totkNormalSource).b;
        alpha = smoothstep(0.0,1.0,alpha + (h-.5)*alpha*(1.0-alpha));
    }
    // Solid Sky sludge uses the same graph as the blended contact layer.
    // Its vertex weight is paint, not framebuffer opacity.
    if (totkSludge != 0 && totkTransparencyOutput >= 200 && totkTransparencyOutput < 300 &&
        !(ptIslandWater != 0 && totkForceOpaqueOutput == 1 && totkVertexCoverage == 0))
        alpha *= vertexColor.a;

    vec3 N = SafeNormalize(normal, vec3(0.0, 0.0, 1.0));
    if (useNormalMap == 1 && totkNormalSource >= 0)
    {
        vec2 mapNormalXY = SampleTextureSlot(totkNormalSource).xy * 2.007874 - 1.00787401;
        if (totkDesertSurface == 1 && ptLightningTemple != 0) mapNormalXY *= .35;
        if (totkSludge != 0 && totkSludgeFlowNormal >= 0)
            mapNormalXY = mix(mapNormalXY,SampleTextureSlot(totkSludgeFlowNormal).xy*2.0-1.0,.55);
        if (totkLayerNormal >= 0)
            mapNormalXY = mix(mapNormalXY,SampleTextureSlot(totkLayerNormal).xy*2.007874-1.00787401,layerWeight);
        float mapNormalZ = sqrt(clamp(1.0 - dot(mapNormalXY, mapNormalXY), 0.0, 1.0));
        vec3 mapNormal = vec3(mapNormalXY, mapNormalZ);
        vec3 T = SafeNormalize(tangent, vec3(0.0));
        vec3 B = SafeNormalize(bitangent, vec3(0.0));
        if (length(T) > 0.001 && length(B) > 0.001)
            N = SafeNormalize(mat3(T, B, N) * mapNormal, N);
    }

    float ao = SelectChannel(
        SampleOutput(totkAoOutput, totkAoSource), totkAoChannel);

    vec4 specularSample = SampleOutput(totkSpecularOutput, totkSpecularSource);
    vec4 metalSample = SampleOutput(totkMetalOutput, totkMetalSource);
    // These channels are output masks. The game resolves their surface response
    // later in deferred lighting, so do not treat the selected specular mask as
    // a literal PBR smoothness value here.
    vec3 specularData = specularSample.rgb;
    vec3 metalData = metalSample.rgb;
    float specularMask = totkSpecularSource >= 0
        ? SelectChannel(vec4(specularData, specularSample.a), totkSpecularChannel)
        : 0.25;
    specularMask = clamp(specularMask, 0.0, 1.0);
    float metal = totkMetalSource >= 0
        ? SelectChannel(vec4(metalData, metalSample.a), totkMetalChannel)
        : 0.0;

    // Character non-metal, skin, hair, and procedural eye materials do not use
    // the packed metal channel as literal metallic color.
    if (totkMaterialBehavior == 0 || totkMaterialBehavior == 10 ||
        totkMaterialBehavior == 100 || totkMaterialBehavior == 101 ||
        totkMaterialBehavior == 104)
        metal = 0.0;

    vec3 I = ptFieldLighting != 0 ? cameraPosition - objectPosition : uViewDirection;
    vec3 V = SafeNormalize(I, vec3(0.0, 0.0, 1.0));
    vec3 L = SafeNormalize(specLightDirection, vec3(0.0, 0.0, 1.0));
    vec3 H = SafeNormalize(L + V, N);
    vec3 R = reflect(-V, N);

    float lambert = max(dot(N, L), 0.0);
    float smoothness = 0.1;
    float center = 0.5;
    float smoothLambert = smoothstep(center, center + (smoothness * 0.5), lambert);
    smoothLambert = clamp(smoothLambert + 0.6, 0.0, 1.0);
    float diffuseLight = smoothLambert * 1.5;
    vec3 color = albedo * diffuseLight * mix(0.65, 1.0, ao)
        * mix(1.0, 0.78, metal) * float(renderDiffuse);
    float sunVisibility = ptFieldLighting != 0 ? fieldVisibility(objectPosition,SafeNormalize(normal,N),L) : 1.;
    float fieldSun = ptFieldSun * sunVisibility;
    if (totkSludge != 0) {
        // Keep the animated amber albedo in the diffuse pass. Only the wet
        // surface catches sky and sun; its control channels are not RGB light.
        float skyPower = ptFieldLighting != 0 ? ptFieldAmbient : 1.0;
        float sunPower = ptFieldLighting != 0 ? fieldSun : 1.0;
        float facing = clamp(abs(dot(N,V)),0.0,1.0);
        float sheen = .012 + .10 * pow(1.0-facing,4.0);
        float shine = lambert * pow(clamp(dot(N,H),0.0,1.0),mix(20.0,60.0,wetness));
        color = albedo * fieldDiffuse(N,L,skyPower,sunPower) * float(renderDiffuse);
        if (ptIslandWater != 0 && totkSludgeMask >= 0) {
            // A hanging stream sees the bright cloud deck below the island.
            // Gn4 slides against the albedo track; use its ridges for the wet coat.
            float cloud = .28+.72*smoothstep(-.05,.75,-R.y);
            float ridge = smoothstep(.36,.68,SampleTextureSlot(totkSludgeMask).r+.12*N.y);
            vec3 amber = vec3(.088,.039,.006)*(.35+.65*ridge);
            color += skyPower*cloud*(amber*float(renderDiffuse) +
                vec3(.68,.79,.95)*sheen*(.32+.68*ridge)*float(renderFresnel));
        }
        color += (.35+.65*wetness) * (vec3(.50,.58,.65) * skyPower * sheen * max(R.y,0.0)
            * float(renderFresnel) + vec3(.18,.15,.10) * sunPower * shine * float(renderSpecular));
    }
    else if (ptFieldLighting != 0) {
        // A missing AO input is neutral, and a normal bound in the SPM slot is not polish.
        float visibility = totkAoSource < 0 ? 1.0 : mix(.52, 1.0, clamp(ao,0.0,1.0));
        if (totkLayerMode >= 5 && renderVertColor == 1) {
            visibility *= mix(.54,1.,clamp(vertexColor.r,0.,1.));
        }
        storeGround(albedo, N, visibility, sunVisibility);
        if (ptGroundCoat != 0) {
            // Blend the two RGB attachments using coverage. Destination
            // alpha retains the opaque receiver's occlusion and sun visibility.
            groundBase.a = alpha;
            groundNormal.a = alpha;
        }
        float sunlight = fieldSun;
        color = albedo * fieldDiffuse(N,L,ptFieldAmbient,sunlight) * visibility * float(renderDiffuse);
        if (ptUnderground != 0 && totkDepthsStructure >= 10) {
            // The articulated parts have a dedicated specular mask in SPM.r;
            // normal B is saturated and would make the whole body glossy.
            float brass = float(totkDepthsStructure == 11);
            float facing = clamp(abs(dot(N,V)),0.,1.);
            float bevel = pow(1.-facing,3.)*float(renderFresnel);
            float polish = sampledTexture1.r;
            vec3 body = TextureColorToLinear(sampledTexture0.rgb,0);
            float fill = ptFieldAmbient*(.96+.35*N.y) + sunlight*smoothstep(-.6,.45,dot(N,L));
            vec3 env = mix(vec3(.055,.078,.07),vec3(.46,.74,.65),smoothstep(-.12,.63,R.y));
            float strip = pow(max(0.,1.-abs(.32-R.y)),18.);
            color = visibility*body*fill*float(renderDiffuse);
            color += (env*(.085+.32*brass)+vec3(.95,.68,.34)*strip*brass)
                *(.08+polish+.38*bevel)*visibility*ptFieldAmbient*float(renderSpecular);
        }
        else if (ptUnderground != 0 && totkDepthsStructure != 0) {
            // Broad ceiling bounce and a low, cool grazing reflection. Keep
            // polish tied to the same layer as the mapped surface normal.
            float polish = totkNormalSource < 0 ? .16 : SampleTextureSlot(totkNormalSource).b;
            if (totkLayerNormal >= 0)
                polish = mix(polish,SampleTextureSlot(totkLayerNormal).b,layerWeight);
            float trim = (totkDepthsStructure == 2 || totkDepthsStructure == 9) ? (totkMetalMap != 0 ? metal : 1.) :
                totkDepthsStructure == 7 && totkMetalMap != 0 ? clamp(metal,0.,1.) : 0.;
            float facing = clamp(abs(dot(N,V)),0.,1.);
            float rim = pow(1.-facing,3.);
            float relief = smoothstep(-.65,.85,dot(N,L));
            vec3 bounce = mix(vec3(.48,.52,.56),vec3(.99,1.04,1.02),N.y*.5+.5);
            vec3 irradiance = bounce*ptFieldAmbient + (.10+.72*relief)*sunlight;
            if (totkDepthsStructure == 8 || totkDepthsStructure == 9) {
                // Warm reflected floor light under the cool cut stone. Tarnish
                // softens the brass without washing out the carved pattern.
                irradiance += ptFieldAmbient * mix(vec3(.24,.16,.095),vec3(.08,.22,.2),.5+.5*N.y);
                polish *= mix(.52,.98,trim);
            } else if (totkDepthsStructure == 6) {
                // The temple's rough ash and cooled crust scatter the fill.
                irradiance *= vec3(1.03,.91,.84);
                polish *= .48;
            } else if (totkDepthsStructure == 3) {
                // Rough boards lose their sheen where dirt covers the roof.
                polish *= .55*(1.-layerWeight);
            } else if (totkDepthsStructure == 4) {
                irradiance += ptFieldAmbient*(.24*rim+.21*max(0.,-dot(N,L)));
                polish *= .18;
            }
            color = albedo*irradiance*visibility*(1.-.25*trim)*float(renderDiffuse);
            if (renderSpecular != 0) {
                vec3 reflected = mix(vec3(.04,.065,.075),vec3(.52,.74,.73),smoothstep(-.4,.85,R.y));
                if (totkDepthsStructure == 9) {
                    reflected += vec3(1.,.73,.34)*pow(max(0.,1.-abs(R.y+.12)),9.)*trim;
                } else if (totkDepthsStructure == 7) {
                    // Polished rail caps pick up narrow highlights. Painted and
                    // oxidized sections retain the wider, much dimmer lobe.
                    polish = clamp(polish*(.75+.65*trim),.0,.93);
                    reflected *= mix(.46,1.,trim);
                    float edge = smoothstep(.22,.91,polish)*(.18+.82*trim);
                    float streak = pow(max(0.,1.-abs(R.y-.23)),12.);
                    reflected += vec3(.98,.84,.58)*edge*streak;
                }
                float lobe = pow(max(0.,dot(N,H)),mix(9.,72.,polish));
                vec3 f0 = mix(vec3(.035),albedo,trim);
                color += visibility*polish*(f0+.13*rim*float(renderFresnel))*
                    (reflected*ptFieldAmbient+sunlight*lambert*lobe);
            }
        }
        else if (totkRoyalGlass != 0) {
            float edge = pow(1. - clamp(abs(dot(N,V)),0.,1.),4.);
            float lines = smoothstep(.05,.46,dot(albedo,vec3(.299,.587,.114)));
            if (totkRoyalGlass == 1) {
                // Alpha blending approximates the scene-color input without
                // sampling the active framebuffer. Keep the tracery solid.
                alpha = mix(p_const_color0.a,1.,max(lines,edge));
            } else if (totkEmissionEnabled != 0) {
                color += mix(p_const_color0.rgb,p_const_color1.rgb,lines) * (.38+.62*lines);
            }
            vec3 sky = mix(vec3(.07,.09,.12),vec3(.45,.62,.78),smoothstep(-.45,.8,R.y));
            color += sky * ptFieldAmbient * (.09+.48*edge) * float(renderFresnel);
        }
        else if (totkDesertSurface == 2) {
            // Polished bronze, with a cool skylight above the warm floor.
            float edge = pow(1.-clamp(abs(dot(N,V)),0.,1.),4.);
            float polish = sampledTexture2.r;
            vec3 env = mix(vec3(.21,.104,.044),vec3(.52,.63,.78),smoothstep(-.45,.72,R.y));
            float band = exp(-48.*abs(R.y-.31)) + .45*exp(-16.*abs(R.x+.42));
            float sun = pow(max(dot(N,H),0.),92.)*sunlight;
            vec3 alloy = mix(vec3(.53,.36,.16),vec3(1.,.86,.55),sampledTexture0.r);
            color *= .52;
            color += mix(alloy,vec3(.98),edge*float(renderFresnel))*polish*visibility*float(renderSpecular)
                *((env+vec3(.72,.72,.65)*band)*ptFieldAmbient+sun);
        }
        else if (ptLightningTemple != 0 && totkDesertSurface == 1) {
            float rim = pow(1.-clamp(abs(dot(N,V)),0.,1.),3.);
            float sparkle = smoothstep(.38,.78,sampledTexture1.b)*pow(max(dot(N,H),0.),44.);
            color += albedo*(.48+.045*sandRipple)*ptFieldAmbient*visibility*float(renderDiffuse);
            color += vec3(.98,.69,.34)*(.037*rim*ptFieldAmbient+.34*sunlight*sparkle)*float(renderSpecular);
        }
        else if (totkDesertSurface == 7 || totkDesertSurface == 8) {
            float gold = totkDesertSurface == 7 ? 1. : 0.;
            float sheen = pow(max(dot(N,H),0.),mix(9.,47.,gold));
            color += albedo * visibility * vec3(.48,.36,.26) * ptFieldAmbient * float(renderDiffuse);
            color += vec3(1.,.68,.25)*visibility*float(renderSpecular) *
                (mix(.028,.34,gold)*sunlight*lambert*sheen + .08*gold*ptFieldAmbient*max(0.,R.y));
        }
        else if (totkWindSurface >= 8) {
            // Frosted icicles, breakable film and dense ice each have
            // separate depth and crack inputs. Keep all three non-emissive.
            float grazing = 1.-clamp(abs(dot(N,V)),0.,1.);
            float rim = grazing*grazing*grazing;
            float frost = smoothstep(.08,.78,.58*sampledTexture0.r+.42*sampledTexture1.r);
            float cracks = totkWindSurface == 9 ? smoothstep(.38,.89,sampledTexture4.r) : 0.;
            vec3 body = mix(p_const_color0.rgb,p_const_color1.rgb,frost);
            body = mix(body,vec3(.58,.82,.98),cracks*.78);
            float highlight = pow(max(dot(N,H),0.),72.)*lambert;
            vec3 sky = mix(vec3(.07,.13,.23),vec3(.55,.84,1.),.5+.5*R.y);
            color = visibility * (body * (fieldDiffuse(N,L,ptFieldAmbient,sunlight) +
                ptFieldAmbient * vec3(.24,.48,.72)) * float(renderDiffuse)
                + sky * ptFieldAmbient * (.09+.52*rim) * float(renderFresnel)
                + vec3(.75,.9,1.) * sunlight * highlight * float(renderSpecular));
            if (totkWindSurface != 10)
                alpha = mix(totkWindSurface == 9 ? .48 : .65,.97,clamp(.65*frost+.6*rim+cracks,0.,1.));
        }
        else if (totkWindSurface == 4 || totkWindSurface == 5) {
            // Two-sided linen transmits a broad band of backlight.
            float scatter = .46*ptFieldAmbient + .32*sunlight*max(-dot(N,L),0.);
            color += albedo * scatter * visibility * float(renderDiffuse);
        }
        else if (totkWindSurface != 0) {
            float snow = totkWindSurface == 2 || totkWindSurface == 3 ? 1. : layerWeight;
            float sky = .5+.5*N.y;
            float roughLight = pow(max(dot(N,H),0.),18.) * lambert;
            color += albedo * vec3(.22,.34,.48) * (.5+.45*sky) * ptFieldAmbient * visibility * float(renderDiffuse);
            color += vec3(.76,.88,1.) * sunlight * visibility * roughLight * mix(.035,.11,snow) * float(renderSpecular);
        }
        else if (totkSkyFinish == 6) {
            // Vertical basalt picks up cool light from the cloud deck below.
            float deck = .5-.5*N.y;
            vec3 scatter = mix(vec3(.35,.39,.47),vec3(.67,.76,.85),deck);
            color += albedo * scatter * ptFieldAmbient * visibility * float(renderDiffuse);
        }
        else if (totkSkyFinish == 4 || totkSkyFinish == 5) {
            // Thin golden canopy: the independent transmission map carries
            // fine vein detail. Ivy instead uses a single cutout atlas.
            float transmission = totkSkyFinish == 4 ?
                clamp(4.*SampleTextureSlot(totkTransparencySource-1).r,0.,1.) : .18;
            float forward = pow(max(dot(-L,V),0.),4.);
            float back = max(-dot(N,L),0.);
            float shade = renderVertColor == 1 ? mix(.62,1.,clamp(vertexColor.r,0.,1.)) : 1.;
            color += albedo * vec3(1.,.83,.46) * visibility * sunlight *
                (back*.36 + transmission*(.35+.8*forward)) * float(renderDiffuse);
            color *= shade;
        }
        else if (totkSkyFinish != 0) {
            float bare = (1.-layerWeight)*visibility;
            float rim = pow(1.-clamp(abs(dot(N,V)),0.,1.),4.);
            float up = clamp(.5+.5*N.y,0.,1.);
            vec3 bounce = mix(vec3(.38,.32,.22),vec3(.34,.42,.53),up);
            color += albedo * bounce * visibility * ptFieldAmbient * float(renderDiffuse);
            float shine = pow(max(dot(N,H),0.),32.) * lambert * sunlight;
            color += bare * (.085*vec3(1.,.93,.78)*shine +
                vec3(.032,.052,.075)*rim*ptFieldAmbient*float(renderFresnel)) * float(renderSpecular);
        }
        else if (totkTempleStone != 0) {
            // Cool sky bounce on the carved ceramic. Moss scatters light
            // diffusely; leave the glazed reflection on exposed stone only.
            float glaze = (1.-layerWeight)*visibility;
            float edge = pow(1.-clamp(abs(dot(N,V)),0.,1.),4.);
            vec3 sky = mix(vec3(.16,.23,.31),vec3(.55,.78,.92),.5+.5*R.y);
            color += albedo * (.68+.28*N.y) * ptFieldAmbient * visibility * float(renderDiffuse);
            color += glaze * (sky * ptFieldAmbient * (.012+.085*edge*float(renderFresnel))
                + vec3(.12,.112,.095) * sunlight * lambert * pow(max(dot(N,H),0.),42.)) * float(renderSpecular);
        }
        else if (totkLayerMode == 6) {
            float polish = mix(SampleTextureSlot(totkNormalSource).b, sampledTexture3.b, layerWeight);
            float lobe = pow(max(dot(N,H),0.),mix(10.,50.,polish));
            color += vec3(.085,.081,.075) * sunlight * visibility * lambert * lobe *
                polish * (1.-.8*layerWeight) * float(renderSpecular);
        }
        else if (totkKorok != 0) {
            // Soft toon bands leave the face legible in the forest shade.
            float wrap = smoothstep(-.36,.56,dot(N,L));
            float edge = 1. - clamp(abs(dot(N,V)),0.,1.);
            float transmission = totkKorok == 2 ? .28 * max(0.,-dot(N,L)) : 0.;
            vec3 fill = vec3(.92,1.,.88) * ptFieldAmbient * (.88+.16*N.y);
            vec3 sun = vec3(1.,.94,.79) * sunlight * (.15+.76*wrap+transmission);
            color = albedo * visibility * (fill+sun) * float(renderDiffuse);
            float sheen = smoothstep(.76,.95,dot(N,H)) * sunlight * float(renderSpecular);
            color += specularMask * visibility * (.024*sheen + .018*edge*edge*ptFieldAmbient*float(renderFresnel));
        }
        else if (totkMaterialBehavior == 105) {
            // Thin leaves transmit sunlight from the reverse side of the card.
            // Keep the branch mask for coverage, independent of canopy shading.
            float back = max(0.,-dot(N,L));
            float through = pow(max(0.,dot(-L,V)),3.);
            vec3 filterColor = totkLeafTransmission != 0 ? sampledTexture2.rgb : vec3(.78,.87,.49);
            color += albedo * filterColor * visibility * sunlight *
                back * (.26 + .40*through) * float(renderDiffuse);
        }
        else if (renderSpecular != 0 && totkMaterialBehavior == 1 && totkSpecularSource == totkNormalSource && totkNormalSource >= 0) {
            // Single-metal hardware packs polish in the normal texture, not
            // in albedo red. Its broad reflection stays tinted by the metal.
            float polish = clamp(SampleTextureSlot(totkNormalSource).b,0.,1.);
            float highlight = pow(max(dot(N,H),0.),mix(12.,76.,polish));
            vec3 sky = mix(vec3(.07,.06,.05),vec3(.42,.53,.65),smoothstep(-.35,.85,R.y));
            vec3 reflection = sky * ptFieldAmbient + vec3(1.,.94,.8) * sunlight * lambert * highlight;
            color += mix(vec3(.045),albedo,.74) * reflection * visibility * polish;
        }
        else if (renderSpecular != 0 && (totkMetalMap != 0 || totkLayerMode == 3)) {
            // Only the explicit metal map tints the reflected light. Normal B
            // controls the width of the highlight on both stone and trim.
            float trim = totkMetalMap != 0 ? clamp(metal,0.,1.) : 0.;
            float polish = specularMask * mix(1.-.55*layerWeight,1.,trim);
            float facing = clamp(dot(N,V),0.,1.);
            float edge = pow(1.-facing,4.);
            vec3 f0 = mix(vec3(.035),albedo,trim);
            vec3 reflectance = mix(f0,vec3(.65),edge);
            float lobe = pow(max(dot(N,H),0.),mix(16.,90.,polish));
            vec3 sky = mix(vec3(.025,.035,.045),vec3(.38,.54,.62),smoothstep(-.35,.8,R.y));
            vec3 sun = vec3(1.,.94,.8)*sunlight*lambert*lobe;
            color *= 1.-.18*trim;
            color += reflectance * polish * visibility * (sky*ptFieldAmbient + sun*1.45);
        }
        else if (renderSpecular != 0 && totkSpecularSource >= 0 && totkSpecularSource != totkNormalSource &&
            totkMaterialBehavior != 104 && totkMaterialBehavior != 100 && totkMaterialBehavior != 101) {
            float polish = totkLayerMode == 1 || totkLayerMode == 2 || totkLayerMode == 5 ? .12 : mix(.18,.85,metal);
            float facing = clamp(dot(N,V),0.0,1.0);
            float glancing = pow(1.0-facing,5.0);
            float lobe = pow(clamp(dot(N,H),0.0,1.0),mix(14.0,68.0,polish));
            float mask = specularMask * visibility * smoothstep(.0,.24,facing);
            vec3 tint = mix(vec3(1.0),albedo,metal);
            vec3 direct = vec3(1.0,.94,.84) * sunlight * lambert * lobe * (.012+.068*polish);
            vec3 sky = vec3(.48,.62,.73) * ptFieldAmbient * max(R.y,0.0);
            color += tint * mask * (direct + sky * (.003 + .028*glancing) * polish);
        }
    }

    if (totkMaterialBehavior == 100)
    {
        // Hair uses a cel multiplier over its albedo. o_specular_hair selects
        // the scalar controlling that response; it is not an RGB highlight.
        vec4 hairOutput = SampleOutput(totkHairSpecularOutput, -1);
        float hairMask = clamp(
            SelectChannel(hairOutput, totkHairSpecularChannel) * specularMask,
            0.0, 1.0)
            * float(totkHairSpecularEnabled)
            * float(renderSpecular);

        float keyLight = dot(N, L);
        float positiveLight = smoothstep(0.08, 0.12, keyLight);
        float grazing = clamp(1.0 - abs(dot(N, V)), 0.0, 1.0);
        float rimBand = smoothstep(0.70, 0.76, grazing);

        vec3 reflectedView = reflect(-V, N);
        float reflectedLight = dot(reflectedView, L);
        float reflectedLow = smoothstep(0.08, 0.12, reflectedLight);
        float reflectedHigh = smoothstep(0.87, 0.93, reflectedLight);
        float hairSpecular = positiveLight * hairMask
            * clamp(reflectedLow * 0.5 + reflectedHigh, 0.0, 1.0);

        vec3 hairLayers = albedo * (1.0 + positiveLight);
        hairLayers *= 1.0 + hairSpecular;
        hairLayers *= 1.0 + rimBand * positiveLight * 0.15;
        // Preserve hair lighting without the hard-coded colored light tint.
        color = hairLayers
            * mix(1.0, 2.0, positiveLight)
            * mix(0.65, 1.0, ao)
            * float(renderDiffuse);
    }

    if (ptFieldLighting == 0 && totkSludge == 0 && renderSpecular == 1 && totkSpecularSource >= 0 &&
        totkMaterialBehavior != 100 && totkMaterialBehavior != 101 &&
        totkMaterialBehavior != 104)
    {
        // The supplied Blender recreation uses the SPM channel to gate stylized
        // lighting bands. Keep the highlight shape material-driven and let the
        // texture control only its strength. Driving both width and strength
        // from SPM makes ordinary cloth and skin look like wet rubber.
        float specularPower = 28.0;
        float materialSpecularScale = 0.026;
        if (totkMaterialBehavior == 1 || totkMaterialBehavior == 2)
        {
            specularPower = 48.0;
            materialSpecularScale = 0.050;
        }
        else if (totkMaterialBehavior == 10)
        {
            specularPower = 24.0;
            materialSpecularScale = 0.020;
        }
        float halfDot = max(dot(N, H), 0.0);
        float specularLobe = pow(halfDot, specularPower);
        float specularBand = smoothstep(0.08, 0.28, specularLobe);

        // Environment reflection from irradiance cubemap
        vec3 envSample = vec3(0.25 + 0.15 * max(R.y, 0.0));
        float envBand = smoothstep(0.34, 0.41, envSample.r);

        float specularStrength = materialSpecularScale * specularMask
            * mix(1.0, 1.65, metal);
        vec3 specularColor = mix(vec3(0.96, 0.95, 1.0), albedo, metal);
        color += specularColor * max(specularBand, envBand) * specularStrength;
    }

    if (ptFieldLighting == 0 && totkSludge == 0 && renderFresnel == 1 && totkMaterialBehavior != 104)
    {
        color += FresnelPass(N, V);
    }

    if (totkMaterialBehavior == 104 && totkEyeGlintEnabled == 1)
    {
        // Match the two sparse highlights in the authored PhysicsTool mask
        // without allocating another sampler that can inherit viewport state.
        vec2 glintUv = StaticTextureUv(totkAlbedoSource);
        float primaryGlint = SoftDisc(glintUv, vec2(0.438, 0.406), 0.052, 0.026);
        float secondaryGlint = SoftDisc(glintUv, vec2(0.555, 0.590), 0.023, 0.012);
        float glintAmount = clamp(primaryGlint * 0.40 + secondaryGlint * 0.24, 0.0, 0.40);
        color = mix(color, vec3(0.56), glintAmount);
    }

    if ((ptUnderground != 0 && totkSpiritSurface != 0) || totkSpiritSurface == 9 ||
        totkSpiritSurface == 14 || totkSpiritSurface >= 17) {
        int graph = totkSpiritSurface;
        float edge = 1.-clamp(abs(dot(N,V)),0.,1.);
        float phase = ptMaterialTime*(6.2831853*800./4096.);
        vec3 light = vec3(0.);
        if (graph == 1 || graph == 2) {
            // The ring stencil is distinct from its scrolling luminous band.
            float mask = sampledTexture2.r;
            if (graph == 1 && totkEmissionSource == 4 && totkForceOpaqueOutput == 0) {
                alpha = smoothstep(.04,.68,sampledTexture4.r);
                mask *= alpha;
            }
            light = p_const_color0.rgb*mask*mask*(.82+.12*sin(phase+objectPosition.y*.75));
        } else if (graph == 3) {
            alpha = smoothstep(.02,.62,sampledTexture3.r);
            light = p_const_color0.rgb*sampledTexture2.r*2.;
        } else if (graph == 4) {
            light = p_const_color0.rgb*sampledTexture3.r*(1.4+.35*sin(phase*3.+objectPosition.y));
        } else if (graph == 5 || graph == 6) {
            // Opaque inner capsule and a separate thin, reflective skin.
            float fresnel = edge*edge*float(renderFresnel);
            float stripe = pow(max(0.,1.-abs(R.y-.4)),14.)*float(renderSpecular);
            if (graph == 5) {
                float wave = sin(phase+sampledTexture3.r*5.+objectPosition.y*2.);
                color *= vec3(.42,.84,.71);
                light = p_const_color1.rgb*sampledTexture5.r*(.24+.13*wave+.6*fresnel);
            } else {
                alpha = .10+.45*fresnel+.22*stripe;
                color = vec3(.14,.37,.33)*(.6+fresnel)+vec3(.8,.95,1.)*stripe;
            }
        } else if (graph == 7 || graph == 8) {
            float trace = sampledTexture3.r;
            if (graph == 7) trace *= .57+.43*sampledTexture5.r;
            light = p_const_color0.rgb*trace*(graph == 7 ? 1.15 : 2.2);
        } else if (graph == 9) {
            vec2 uv = StaticTextureUv(0);
            float ripple = .5+.5*sin(phase*2.+sampledTexture1.r*4.+uv.y*8.);
            float thread = texture(Texture0,uv+vec2(.045*(ripple-.5),0.)).r;
            float core = smoothstep(.04,.58,thread+.12*sampledTexture2.g);
            alpha = (.18+.76*core)*vertexColor.a;
            color = vec3(.003,.12,.08)*(.5+core);
            light = mix(p_const_color0.rgb,p_const_color1.rgb,.2+.6*ripple)*core;
        } else if (graph == 10 || graph == 16) {
            // The spirit gem's indirect map distorts its inner light. The
            // red channel of Gn4 carries the inscription, not the entire gem.
            vec2 uv = StaticTextureUv(4)+(sampledTexture2.rg-.5)*.24;
            float fire = texture(Texture4,uv+.1*vec2(cos(phase),sin(phase))).r;
            vec2 marking = graph == 16 ? sampledTexture6.rg : sampledTexture7.rg;
            color = mix(TextureColorToLinear(sampledTexture0.rgb,0),p_const_color1.rgb,.45)*float(renderDiffuse);
            float inner = .16+fire*1.7+marking.g*.45+edge*edge;
            light = p_const_color0.rgb*inner+vec3(1.,.73,.44)*marking.r*3.;
        } else if (graph == 11) {
            light = sampledTexture4.rgb*sampledTexture5.r*sampledTexture6.r*p_const_value0;
        } else if (graph == 12 || graph == 13) {
            float veins = sampledTexture3.r;
            if (graph == 13) {
                color = vec3(.032,.008,.022)*(.5+sampledTexture2.r)*float(renderDiffuse);
                veins *= smoothstep(.08,.65,sampledTexture2.r);
            }
            light = vec3(1.65,.046,.029)*veins*(.45+.55*veins);
        } else if (graph == 14) {
            light = (p_const_color0.rgb*sampledTexture3.r+p_const_color1.rgb*sampledTexture4.r)*p_const_value0;
        } else if (graph == 15) {
            color = p_const_color0.rgb*(.10+.82*float(totkEmissionEnabled))*sampledTexture0.r;
        } else if (graph == 17) {
            // Time: the graph routes slot 3 to refraction, not emission.
            // Gn4.r is the inscription; Gn4.g carries the inner falloff.
            vec2 bend = sampledTexture3.rg*2.-1.;
            vec2 parallax = vec2(dot(tangent,V),dot(bitangent,V));
            vec2 uv = StaticTextureUv(4)+.052*bend+.085*parallax;
            vec2 drift = vec2(cos(phase*.55),sin(phase*.55));
            float wave = texture(Texture2,uv+.12*drift).r-.5;
            float fire = texture(Texture4,uv+.18*wave+.08*drift).r;
            float veil = texture(Texture5,uv*1.6-.14*drift).r;
            float glyph = smoothstep(.06,.68,sampledTexture7.r);
            float depth = clamp(.6*sampledTexture7.g+fire+.32*veil,0.,1.);
            vec3 gold = mix(vec3(.42,.125,.008),vec3(1.,.68,.098),depth);
            color = (.7*gold+.30*TextureColorToLinear(sampledTexture1.rgb,1))*(.56+.44*lambert);
            color += vec3(1.,.86,.46)*(.48*edge*edge+.36*pow(max(dot(N,H),0.),36.));
            light = vec3(1.,.56,.045)*(.14+.48*fire+.22*veil);
            light += vec3(1.,.97,.7)*glyph*(4.+.45*sin(phase));
            alpha = .94+.06*edge;
        } else if (graph == 18) {
            // Only the painted luminous parts of the atlas carry Emc.
            float lamp = smoothstep(.025,.43,sampledTexture3.r);
            color *= 1.24;
            light = vec3(.72,1.,.79)*lamp*(2.5+.20*sin(phase));
        } else if (graph == 19) {
            color *= 1.28;
            color += vec3(1.,.28,.025)*smoothstep(.16,.55,sampledTexture0.r-sampledTexture0.g*.55);
        }
        if (totkEmissionEnabled != 0 && TextureSlotEnabled(totkEmissionSource)) {
            float peak = max(light.r,max(light.g,light.b));
            color += light/(1.+peak);
        }
    }
    else if (totkGloom != 0) {
        // Independent bark, emissive veins and control masks. Never use
        // the packed normal from the expression fallback as radiance.
        float phase = ptMaterialTime * (6.2831853 * 620. / 4096.);
        float wave = .78 + .22*sin(phase + objectPosition.y*.52 + sampledTexture0.r*4.);
        float edge = 1. - clamp(abs(dot(N,V)),0.,1.);
        float veins;
        if (totkGloom == 1)
            veins = smoothstep(.22,.83,sampledTexture5.r) * (.22 + .78*sampledTexture6.r);
        else if (totkGloom == 2)
            veins = smoothstep(.37,.92,sampledTexture6.r);
        else
            veins = smoothstep(.15,.86,sampledTexture0.g);
        color = albedo * vec3(.62,.33,.54) + vec3(.012,.002,.011);
        color += vec3(.96,.009,.065) * veins * wave + vec3(.072,.011,.042)*edge*edge;
    }
    else if (totkZonaite != 0) {
        float facing = clamp(abs(dot(N,V)),0.,1.);
        float edge = pow(1.-facing,3.);
        float glint = pow(max(0.,dot(reflect(-V,N),normalize(vec3(.3,.8,-.5)))),32.);
        if (totkZonaite == 1) {
            float metal = sampledTexture1.r;
            color = albedo * (.28 + .36*max(N.y,0.)) + vec3(.085,.21,.19)*metal*(.46*edge+glint);
        } else {
            float seam = smoothstep(.01,.74,sampledTexture5.g);
            float ridge = clamp(sampledTexture3.r*6.,0.,1.);
            color = albedo * (.31+.32*max(N.y,0.)) + vec3(.07,.095,.094)*(edge + glint);
            color += vec3(.011,.84,.59) * (seam + .17*ridge);
        }
    }
    else if (totkLuminous != 0) {
        if (totkLuminous == 5) {
            vec3 pigment = sampledTexture0.rgb;
            float chroma = max(max(pigment.r,pigment.b)-pigment.g,pigment.g-pigment.r);
            float tips = smoothstep(.045,.23,chroma) * smoothstep(.25,.67,max(pigment.r,pigment.b));
            color += albedo * (1.15*tips);
        } else if (totkLuminous == 4) {
            color += albedo * vec3(.33,.65,.44) * smoothstep(.23,.55,sampledTexture0.g);
        } else if (totkLuminous == 3) {
            color += sampledTexture3.rgb * vec3(.95,1.18,1.03);
        } else {
            vec3 tint = totkLuminous == 1 ? p_const_color0.rgb : vec3(.46,.85,1.);
            color += tint * smoothstep(.035,.77,sampledTexture3.r);
        }
    }
    else if (totkSoul == 1 && totkEmissionEnabled != 0) {
        // Remap the packed soul pattern through the material's two dim reds.
        // Skin AO and the view-dependent effect mask must never become RGB.
        float edge = 1. - clamp(abs(dot(N,V)),0.,1.);
        float pattern = smoothstep(.46,.86,sampledTexture3.r) * sampledTexture3.g;
        float glow = pattern * (.16 + .84*edge*edge) * sampledTexture5.r;
        color += p_const_color2.rgb * sampledTexture4.r + p_const_color3.rgb * glow;
    }
    else if (totkSoul == 2 && totkEmissionEnabled != 0) {
        color += p_const_color0.rgb * sampledTexture7.r * (.55 + sampledTexture3.r);
    }
    else if (totkDesertSurface >= 2 && totkDesertSurface <= 6) {
        if (totkEmissionEnabled != 0 && TextureSlotEnabled(totkEmissionSource)) {
            vec3 pattern = SampleTextureSlot(totkEmissionSource).rgb;
            if (totkDesertSurface == 5) {
                // The cocoon's HDR parameters are not display multipliers.
                vec3 tint = totkEmissionIsMask != 0 ? min(p_const_color0.rgb,vec3(1.)) : pattern;
                color += tint * (.22+.07*sin(ptMaterialTime*1.78+objectPosition.y)) * pattern.r;
            } else if (totkDesertSurface == 6) {
                color += vec3(1.,.62,.09)*pattern.r*(.56+.14*sin(ptMaterialTime*2.3));
            } else {
                float strength = totkDesertSurface == 4 ? 1.5 : .48;
                color += vec3(1.,.81,.45)*strength*pattern.r;
            }
        }
    }
    else if (totkWindSurface == 6 || totkWindSurface == 7) {
        if (totkEmissionEnabled != 0 && TextureSlotEnabled(totkEmissionSource)) {
            float glyph = SampleTextureSlot(totkEmissionSource).r;
            vec3 light = max(p_const_color0.rgb,vec3(0.));
            float peak = max(light.r,max(light.g,light.b));
            color += light * smoothstep(.04,.82,glyph) / (1.+peak);
        }
    }
    else if (totkIceSheen != 0) {
        float glint = smoothstep(.35,.9,sampledTexture4.r);
        color += vec3(.055,.115,.16) * glint * clamp(p_const_value1,0.0,1.0);
    }
    else if (totkKeyCrystal != 0) {
        // Separate the cut surface, refracted inner veins and surface inscription.
        vec2 offset = vec2(dot(tangent,V),dot(bitangent,V))*(.065-.04*sampledTexture3.r);
        float inner = texture(Texture3,TextureUv(3)+offset).r;
        float facet = smoothstep(.24,.84,inner*.65+.35*sampledTexture4.r);
        float edge = pow(1.-clamp(abs(dot(N,V)),0.,1.),2.);
        float strata = smoothstep(.26,.93,sampledTexture6.r+.25*(sampledTexture7.r-.5));
        vec3 jade = mix(p_const_color0.rgb,p_const_color1.rgb,.18+.6*facet);
        vec3 shell = sampledTexture0.rgb*vec3(.06,.34,.23)*(.36+.64*lambert);
        color = shell + jade*(.04+.18*strata)*(.4+.6*facet)
              + vec3(.5,.96,.91)*pow(max(dot(N,H),0.),56.)*.46;
        if (totkEmissionEnabled != 0 && TextureSlotEnabled(totkEmissionSource)) {
            float pulse = sin(ptMaterialTime*(6.2831853*1152./4096.)+inner*3.+vertexColor.g*2.);
            color += jade*(.09+.32*facet*strata+.055*pulse) + p_const_color0.rgb*(.46*edge);
            color += vec3(.76,1.,.66)*sampledTexture5.r*(1.65+.2*pulse);
        }
    }
    else if (totkEmissionEnabled == 1 && TextureSlotEnabled(totkEmissionSource))
    {
        vec3 emissionSample = SampleTextureSlot(totkEmissionSource).rgb;
        vec3 emission = TextureColorToLinear(emissionSample, totkEmissionSource);
        if (ptUnderground != 0 && totkDepthsBeacon == 1)
        {
            // Low mask values belong to the stone housing. Value2 drives
            // the luminous core, while values 0 and 1 delimit the transition.
            float core = smoothstep(p_const_value0,max(p_const_value0+.001,p_const_value1),emissionSample.r);
            emission = p_const_color0.rgb * core * emissionSample.r * max(0.,p_const_value2);
        }
        else if (ptUnderground != 0 && totkYigaMark != 0)
        {
            vec3 ink = totkYigaMark == 1 ? p_const_color1.rgb * p_const_value0 : p_const_color0.rgb;
            float mask = totkYigaMark == 1 ? sampledTexture2.r : emissionSample.r;
            vec3 radiance = max(vec3(0.),ink)*mask;
            emission = radiance / (1.+max(radiance.r,max(radiance.g,radiance.b)));
        }
        else if (totkLamp != 0)
        {
            // Keep the lit pattern independent of the sun. Compress peak
            // radiance as a unit to retain warm hues in the display preview.
            vec3 pattern = totkEmissionIsMask != 0 ? emissionSample.rrr : emission;
            if (totkLamp == 2) pattern = emissionSample.rrr * albedo;
            vec3 radiance = max(pattern * p_const_color0.rgb,vec3(0.)) * max(totkEmissionStrength,0.);
            float peak = max(radiance.r,max(radiance.g,radiance.b));
            emission = radiance / (1. + peak);
        }
        else if (totkInlayMask != 0)
        {
            // The low nonzero floor of the mask is unlit stone. Compress
            // the authored HDR strength for the editor's display pass.
            float glow = smoothstep(.08,.95,emissionSample.r) * max(totkEmissionStrength,0.);
            emission = max(p_const_color1.rgb,vec3(0.)) * glow / (1.+glow);
        }
        else if (totkEmissionIsMask == 1)
        {
            emission = emissionSample.rrr
                * max(p_const_color0.rgb, vec3(0.0))
                * max(totkEmissionStrength, 0.0);
        }
        color += emission;
        if (totkEmissionIsMask == 1 && totkSecondaryEmissionSource >= 0 &&
            TextureSlotEnabled(totkSecondaryEmissionSource))
        {
            vec4 secondary = SampleTextureSlot(totkSecondaryEmissionSource);
            color += secondary.rrr * max(p_const_color1.rgb, vec3(0.0))
                * max(totkEmissionStrength, 0.0);
        }
    }

    if (totkWhirlpool != 0) {
        // The funnel UVs already turn towards the throat. Use only the
        // material's looping SRTs so pausing material animation stops the flow.
        float radius = clamp(vertexColor.g,0.,1.);
        float rim = 1.-smoothstep(.68,1.,radius);
        float depth = 1.-smoothstep(.10,.66,radius);
        vec2 ripple = sampledTexture0.rg - .5;
        float turbulence = sampledTexture2.r;
        float phase = 6.2831853*(4.*f_raw_texcoord0.x + totkTextureSrt0.w + .55*ripple.x);
        float crest = smoothstep(.16,.98,sin(phase)+.38*sin(2.*phase + 6.*turbulence));
        float spray = smoothstep(.07,.48,turbulence + abs(ripple.y)*1.5);
        float foam = (.08 + .68*crest)*spray + .15*crest*crest;
        bool affected = p_const_color1.r > .02;
        vec3 current = affected ? vec3(.30,.165,.052) : vec3(.018,.16,.21);
        vec3 froth = affected ? vec3(.88,.67,.36) : p_const_color2.rgb;
        float facing = clamp(abs(dot(V,N)),0.,1.);
        color = mix(current,p_const_color1.rgb,depth);
        color *= .82 + .25*crest + 1.5*ripple.y;
        color = mix(color,froth,(foam+.08*pow(1.-facing,3.))*(1.-.63*depth));
        float throat = 1.-smoothstep(.11,.25,radius);
        color = mix(color,p_const_color1.rgb*.22,throat);
        alpha = mix(vertexColor.a * rim * (.62+.38*max(depth,foam)),1.,throat);
    }
    else if (totkImpactFoam != 0) {
        // Polar UVs pinch at the impact point. Blend into a planar sample
        // there, with the same animation offset as the outer foam.
        float core = texture(Texture0,objectPosition.xz*.12+totkTextureSrt0.zw).a;
        float spray = smoothstep(.16,.84,mix(sampledTexture0.a * sampledTexture1.a,
            core*core,smoothstep(.60,.95,vertexColor.r)));
        float coverage = smoothstep(.02,.90,vertexColor.g) * vertexColor.a;
        color = mix(vec3(.33,.56,.63),vec3(.89,.97,1.),spray);
        alpha = coverage * (.12 + .64*spray + .16*vertexColor.r);
        if (ptIslandWater != 0) {
            // Let the two travelling normal layers break up the outward
            // wash. Vertex green keeps it inside the painted splash rim.
            vec2 chop = sampledTexture2.rg + sampledTexture3.rg - 1.;
            float crest = smoothstep(.40,.74,spray+.85*chop.y+.32*chop.x);
            float wash = mix(crest,spray,vertexColor.r);
            color = mix(vec3(.22,.57,.63),vec3(.87,.97,1.),wash)*(.68+.16*ptFieldAmbient+.19*fieldSun);
            alpha = coverage * (.045 + .72*wash + .21*vertexColor.r);
        }
    }
    else if (ptIslandWater != 0 && (totkSkyCascade == 1 || totkSkyCascade >= 3)) {
        // The two SRT tracks carry different scroll rates. Their alphas are
        // water density; the dark RGB is not the color of the falling sheet.
        bool connected = totkSkyCascade == 1 || totkSkyCascade == 3 || totkSkyCascade == 5;
        bool narrow = totkSkyCascade == 6;
        float height = connected ? objectPosition.y-ptWaterline : 100.;
        float impact = 1.-smoothstep(.0,3.4,height);
        float lip = narrow ? 0. : smoothstep(.25,.98,vertexColor.g);
        float primary = sampledTexture0.a;
        float secondary = sampledTexture1.a;
        vec2 ripple = sampledTexture2.rg-.5;
        float mist = 0.;
        float breakup = 0.;
        if (totkSkyCascade == 5) {
            // The short falls have a distortion map ahead of the two ribbons.
            primary = sampledTexture1.a;
            secondary = sampledTexture2.a;
            ripple = sampledTexture3.rg + sampledTexture4.rg - 1.;
            breakup = sampledTexture0.r-.4;
            mist = sampledTexture5.r;
        } else if (narrow) {
            // The dragon fountain binds its bake in slot 3, the clock in 4.
            ripple += (totkAoSource == 3 ? sampledTexture4.rg : sampledTexture3.rg)-.5;
            breakup = primary-secondary;
        } else {
            ripple += sampledTexture3.rg-.5;
            breakup = sampledTexture6.r-.5;
            mist = sampledTexture4.a*sampledTexture5.a;
        }
        float density = .62*primary + .38*secondary + .18*breakup + .48*ripple.y;
        float streaks = smoothstep(.33,.82,density);
        float bubbles = smoothstep(.24,.88,mist+.24*streaks);
        float foam = clamp(.67*streaks + bubbles*(.19+.23*lip+.31*impact) + .20*impact,0.,1.);
        float grazing = 1.-clamp(abs(dot(N,V)),0.,1.);
        float sun = fieldSun;
        float skyLight = clamp(.78+.26*ptFieldAmbient+.16*sun*abs(dot(N,L)),.68,1.15);
        vec3 veil = mix(vec3(.095,.43,.58),vec3(.37,.75,.84),.30*lip+.52*grazing);
        vec3 whitewater = mix(vec3(.72,.92,1.),vec3(1.,.99,.92),.24*sun);
        if (totkSkyCascade == 1) {
            // Lanayru's clean and muddy ribbons share all seven samplers.
            // The suspended sediment is encoded in the body and shadow colors.
            float sediment = smoothstep(.0,.17,p_const_color0.r-p_const_color0.g);
            vec3 silt = mix(p_const_color3.rgb,p_const_color0.rgb,.72+.26*lip);
            veil = mix(veil,silt,sediment);
            whitewater = mix(whitewater,mix(p_const_color0.rgb,vec3(1.,.85,.56),.72),sediment);
        } else if (narrow) {
            // A thin stream has a clear core and a moving specular rim.
            float glint = smoothstep(.42,.92,grazing+.65*abs(ripple.x));
            veil = mix(p_const_color2.rgb,p_const_color0.rgb,.22+.60*glint);
            foam = clamp(.85*foam+.37*glint,0.,1.);
        }
        color = mix(veil,whitewater,foam)*skyLight;
        alpha = (.38+.43*foam+.08*grazing+.09*impact)*clamp(vertexColor.a,0.,1.);
        if (connected) alpha *= smoothstep(-.15,.34,height);
        if (alpha < .004) discard;
    }
    else if (totkSkyCascade == 1) {
        // SRTs carry both the speed and direction. Green falls off from
        // the lip, while the two alpha channels describe different streaks.
        float lip = smoothstep(.2,.9,vertexColor.g);
        vec2 perturb = sampledTexture2.rg + sampledTexture3.rg - 1.;
        float ribbon = sampledTexture0.a*.62 + sampledTexture1.a*.38;
        float breakup = sampledTexture6.r-.5;
        float streak = smoothstep(.32,.83,ribbon+.22*breakup+.42*perturb.y);
        float mist = smoothstep(.38,.9,sampledTexture4.a*sampledTexture5.a+.24*streak);
        float height = objectPosition.y-ptWaterline;
        float spray = 1.-smoothstep(.0,2.2,height);
        float froth = clamp(.52*streak+(.18+.17*lip+.38*spray)*mist+.08*spray,0.,1.);
        vec3 water = p_const_color0.rgb * vec3(3.8,6.0,5.5);
        vec3 frothColor = vec3(.72,.92,1.) * (.86+.14*abs(dot(N,L)));
        color = mix(water,frothColor,froth);
        alpha = (.36+.45*froth+.14*lip)*smoothstep(-.18,.38,height)*vertexColor.a;
        if (alpha < .004) discard;
    }
    else if (totkSkyCascade == 2) {
        // Shallow, horizontal ripples around small overflows. Use the
        // independently drifting height fields, not the dark albedo as foam.
        float swell = sampledTexture2.r + sampledTexture6.r;
        vec2 chop = sampledTexture4.rg + sampledTexture5.rg - 1.;
        float crest = smoothstep(.88,1.48,swell+.65*chop.y);
        color = mix(vec3(.03,.26,.32),vec3(.64,.89,.96),crest);
        alpha = smoothstep(.0,.95,vertexColor.a)*(.28+.44*crest);
    }
    else if (totkWaterPreview != 0) {
        float foam = totkAlbedoSource < 0 ? 0.0 : clamp(dot(SampleTextureSlot(totkAlbedoSource).rgb,vec3(.299,.587,.114)),0.0,1.0);
        if (totkCascadeLayers != 0) {
            // Keep broad streaks on the slower UV set; fast foam only breaks up the surface.
            float sheet = sampledTexture2.r;
            foam = mix(sheet, sampledTexture1.r, .25);
        }
        if (totkPoolWaves != 0) {
            vec2 ripple = sampledTexture1.xy + sampledTexture2.xy - 1.0;
            N = SafeNormalize(normal + vec3(ripple.x,0.0,ripple.y) * .38,N);
        }
        float rim = pow(clamp(1.0-abs(dot(N,V)),0.0,1.0),3.0);
        vec3 body = clamp((totkWaterPlanePreview != 0 ? p_const_color1.rgb : p_const_color0.rgb) * 8.0,vec3(.005),vec3(.7));
        if (totkWaterPlanePreview != 0) foam = 0.0;
        color = mix(body, clamp(p_const_color3.rgb,vec3(.08),vec3(1.0)), .08*rim + .66*foam);
        alpha *= .52 + .44*max(rim,foam);
    }
    if (totkFoamProxy != 0) {
        vec4 mask=SampleTextureSlot(0);
        alpha=mask.a*smoothstep(.04,.92,dot(mask.rgb,vec3(.299,.587,.114)))*.8;
        color=vec3(.70,.84,.85);
    }
    if (totkSplashCoverage != 0) {
        float spray = sampledTexture0.a*sampledTexture1.a;
        float billow = smoothstep(.10,.70,spray+.5*(sampledTexture2.g-sampledTexture3.g));
        color = mix(vec3(.25,.57,.65),vec3(.92,.98,1.),billow);
        alpha = clamp(vertexColor.a,0.,1.)*(.10+.76*billow);
        if (ptIslandWater != 0) {
            float drift = sampledTexture4.a + .75*(sampledTexture5.g-.5);
            float sprayEdge = smoothstep(.36,.85,drift+.21*billow);
            color *= .71+.14*ptFieldAmbient+.19*fieldSun;
            alpha *= .45+.55*sprayEdge;
        }
    }
    if (ptSoftFoam != 0 && (totkImpactFoam != 0 || totkSplashCoverage != 0 || totkFoamProxy != 0)) {
        // The splash skirt can turn upright. Fade against the nearest solid
        // surface in metres, without erasing the sides seen at grazing angles.
        float z = texelFetch(ptFoamDepth,ivec2(gl_FragCoord.xy),0).r;
        float bed = ptFoamProjection.y / (2.*z - 1. + ptFoamProjection.x);
        float gap = (bed - 1./gl_FragCoord.w) * max(.08,abs(dot(SafeNormalize(normal,N),V)));
        alpha *= smoothstep(.005,.45,gap);
    }
    if (totkWarpAura != 0) {
        // This seal is an effect card, not an opaque yellow surface. Keep the
        // control textures out of RGB and taper the preview at the card boundary.
        vec2 uv=clamp(f_raw_texcoord0,0.0,1.0);
        vec2 edge=min(uv,1.0-uv);
        float coverage=smoothstep(0.0,.15,min(edge.x,edge.y))*SampleTextureSlot(0).r;
        alpha=clamp(coverage*p_const_value6,0.0,.75);
        if (ptShrineEffects!=0) alpha*=.24;
        color=ptShrineEffects!=0 ? vec3(.015,.32,.23) : max(p_const_color0.rgb,vec3(0.0));
        if (ptShrineEffects==2) {
            // The back seal fills the aperture left open in the VFX mesh.
            float flow=texture(Texture1,uv*1.35+vec2(.016,-.058)*ptMaterialTime).r;
            float filaments=texture(Texture0,uv+vec2(.038*flow,-.079*ptMaterialTime)).r;
            alpha=clamp((.48+.58*coverage)*smoothstep(.0,.12,min(edge.x,edge.y)),0.,.95);
            color=mix(vec3(.004,.065,.079),vec3(.02,1.,.50),smoothstep(.12,.86,filaments+.24*flow));
        }
        if (alpha < .005) discard;
    }
    if (totkLightroot == 2) {
        // The seal geometry wraps the whole branch. The emissive pattern,
        // not its opaque alpha channel, determines strand coverage.
        float pattern = max(sampledTexture0.r, sampledTexture0.g);
        alpha = .78 * smoothstep(.09,.9,pattern);
        if (alpha < .005) discard;
        color = p_const_color0.rgb * (.5 + .5 * pattern);
    } else if (totkLightroot == 3) {
        float membrane = dot(sampledTexture4.rgb,vec3(.3,.5,.2));
        float glow = smoothstep(.07,.96,sampledTexture5.g);
        float rim = 1.0 - abs(dot(N,V));
        color = mix(vec3(.44,.105,.025),vec3(1.2,.94,.51),glow);
        color *= (.62 + .55*membrane) * (1.0 - .35*rim*rim);
    }
    if (ptForestAffected != 0 && (totkDekuTree != 0 || totkKorok != 0)) {
        // Preview the unwell grove without changing shared material palettes.
        float gray = dot(color,vec3(.299,.587,.114));
        color = mix(color,gray*vec3(.72,.68,.84),.62) * .68;
    }
    vec3 displayColor=LinearToSrgb(color);
    fragColor = vec4(displayColor, alpha);

}
