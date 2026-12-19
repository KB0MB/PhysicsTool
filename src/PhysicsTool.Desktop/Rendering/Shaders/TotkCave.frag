#version 330 core
in vec2 vAlbedoUv;
in vec2 vSpmUv;
in vec2 vNormalUv;
in vec2 vAmbientOcclusionUv;
in vec3 vNormal;
in vec3 surfacePosition;
flat in ivec3 slots;
uniform sampler2D layers[8];
uniform int caveSlices[8];
uniform int available, heightfield;
uniform int underground;
uniform int hasGloom;
uniform float gloomTime;
#ifdef GL_ES
precision highp sampler2DArray;
#endif
uniform int liveTerrain;
uniform vec2 terrainOrigin;
uniform sampler2D terrainLookup;
uniform sampler2DArray terrainNodes, terrainColor, terrainDetail;
uniform vec3 light;
uniform float ambient, direct, brightness;
uniform int ptCliffContact;
uniform sampler2D ptGroundBase, ptGroundNormal, ptGroundDepth;
uniform vec3 ptEye;
uniform vec2 ptTerrainProjection;
#ifdef GL_ES
layout(location=0)
#endif
out vec4 FragColor;
vec3 sampleLayer(int i, vec2 uv, vec2 dx, vec2 dy)
{
    if ((available & (1<<i))==0) return vec3(.25);
    switch(i){
        case 0: return textureGrad(layers[0],uv,dx,dy).rgb;
        case 1: return textureGrad(layers[1],uv,dx,dy).rgb;
        case 2: return textureGrad(layers[2],uv,dx,dy).rgb;
        case 3: return textureGrad(layers[3],uv,dx,dy).rgb;
        case 4: return textureGrad(layers[4],uv,dx,dy).rgb;
        case 5: return textureGrad(layers[5],uv,dx,dy).rgb;
        case 6: return textureGrad(layers[6],uv,dx,dy).rgb;
        default: return textureGrad(layers[7],uv,dx,dy).rgb;
    }
}
struct GroundSample {
    vec3 color;
    float height;
    vec3 slope;
};

vec3 layerConfig(int id)
{
    return texelFetch(terrainLookup,ivec2(id % 16,16 + id / 16),0).xyz;
}

GroundSample readGround(vec3 config, vec2 uv, vec2 dx, vec2 dy)
{
    vec3 address = vec3(uv * config.xy,config.z);
    vec3 rgb = textureGrad(terrainColor,address,dx * config.xy,dy * config.xy).rgb;
    vec3 packedData = textureGrad(terrainDetail,address,dx * config.xy,dy * config.xy).rgb;
    return GroundSample(rgb,packedData.b,vec3(2.0 * packedData.rg - 1.0,0.0));
}

GroundSample caveLayer(int slot, vec2 uv, vec3 across, vec3 along)
{
    vec2 dx = dFdx(uv), dy = dFdy(uv);
    int slice = caveSlices[slot];
    if (liveTerrain == 0 || slice < 0)
        return GroundSample(sampleLayer(slot,uv,dx,dy),.5,vec3(0.0));
    GroundSample layer = readGround(vec3(1.0,1.0,float(slice)),uv,dx,dy);
    // Each painted projection has its own orientation, even on the same triangle.
    vec3 u = across * dx.x + along * dy.x;
    vec3 v = across * dx.y + along * dy.y;
    float scale = inversesqrt(max(1.e-20,max(dot(u,u),dot(v,v))));
    layer.slope = (u * layer.slope.x + v * layer.slope.y) * scale;
    return layer;
}

GroundSample paintGround(vec3 a, vec3 b, float weight, vec2 uv, vec2 dx, vec2 dy)
{
    GroundSample base = readGround(a,uv,dx,dy);
    if (weight <= 0.0) return base;
    GroundSample coat = readGround(b,uv,dx,dy);
    float wa = (1.0-weight) * (.125+base.height);
    float wb = weight * (.125+coat.height);
    float coverage = wb / (wa+wb);
    return GroundSample(mix(base.color,coat.color,coverage),mix(base.height,coat.height,coverage),
                        mix(base.slope,coat.slope,coverage));
}

void resolveGround(inout vec3 rgb, inout vec3 n, vec3 dx, vec3 dy)
{
    // Fade to the bake when a pixel covers roughly a baked texel.
    float footprint = max(length(dx),length(dy));
    float texel = 100.0 / float(textureSize(layers[0],0).x);
    float strength = 1.0 - smoothstep(.45,1.4,footprint / texel);
    if (strength <= 0.0) return;
    ivec2 cell = clamp(ivec2((surfacePosition.xz-terrainOrigin) / 62.5),ivec2(0),ivec2(15));
    vec4 page = texelFetch(terrainLookup,cell,0);
    if (page.w < 0.0) return;

    // Material IDs are discrete. Only the coverage channel interpolates across texels.
    vec2 pixel = (surfacePosition.xz-page.xy)*page.z + 2.0;
    ivec3 size = textureSize(terrainNodes,0);
    ivec2 point = clamp(ivec2(pixel),ivec2(0),size.xy-1);
    ivec2 ids = ivec2(texelFetch(terrainNodes,ivec3(point,int(page.w)),0).rg*255.0+.5) & ivec2(127);
    float weight = textureLod(terrainNodes,vec3(pixel/vec2(size.xy),page.w),0.0).b;
    if (ids.x == ids.y) weight = 0.0;
    vec3 a = layerConfig(weight >= 1.0 ? ids.y : ids.x);
    vec3 b = layerConfig(ids.y);
    if (a.z < 0.0 || (weight > 0.0 && b.z < 0.0)) return;
    if (weight >= 1.0) weight = 0.0;

    vec3 axes = n*n;
    axes *= axes;
    axes /= dot(axes,vec3(1.0));
    vec3 result = vec3(0.0), slope = vec3(0.0);
    if (axes.y > .001) {
        GroundSample ground = paintGround(a,b,weight,surfacePosition.xz,dx.xz,dy.xz);
        result += axes.y * ground.color;
        slope.xz += axes.y * ground.slope.xy;
    }
    if (axes.x > .001) {
        GroundSample wall = paintGround(a,b,weight,surfacePosition.zy,dx.zy,dy.zy);
        result += axes.x * wall.color;
        slope.zy += axes.x * wall.slope.xy;
    }
    if (axes.z > .001) {
        GroundSample wall = paintGround(a,b,weight,surfacePosition.xy,dx.xy,dy.xy);
        result += axes.z * wall.color;
        slope.xy += axes.z * wall.slope.xy;
    }
    rgb = mix(rgb,result,strength);
    n = normalize(n + .55 * strength * (slope - n*dot(n,slope)));
}

#include "TotkFieldLight.glsl"
void blendGround(inout vec3 base, inout vec3 n, inout float sun, inout float ao)
{
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    float behind = texelFetch(ptGroundDepth,pixel,0).r;
    if (behind >= 1.0) return;
    vec2 z = 2.0*vec2(behind,gl_FragCoord.z)-1.0+ptTerrainProjection.x;
    if (abs(z.x*z.y) <= 1.e-12) return;
    float gap = (behind-gl_FragCoord.z)*abs(2.0*ptTerrainProjection.y/(z.x*z.y));
    if (gap <= -4.0) discard;
    if (gap >= 4.0) return;
    vec4 rock = texelFetch(ptGroundBase,pixel,0);
    vec4 normalSun = texelFetch(ptGroundNormal,pixel,0);
    vec3 rockN = normalize(normalSun.xyz*2.0-1.0);
    // Measure separation along the underlying surface, not just the view axis.
    vec3 ray = normalize(ptEye-surfacePosition);
    float separation = gap * max(.3,abs(dot(rockN,ray)));
    if (separation <= -1.2) discard;
    // Keep the front surface's depth even on the rock side of the seam.
    gl_FragDepth = min(behind,gl_FragCoord.z);
    float w = 1.0-smoothstep(-1.2,1.2,separation);
    base = mix(base,rock.rgb*rock.rgb,w);
    vec3 blended = mix(n,rockN,w);
    if (dot(blended,blended) > 1.e-5) n = normalize(blended);
    sun = mix(sun,normalSun.a,w);
    ao = mix(ao,rock.a,w);
}

vec3 gloomGround(vec3 rock, vec3 n)
{
    vec2 world = surfacePosition.xz;
    vec2 uv = clamp(world / vec2(10000.,8000.) + .5, vec2(.0007), vec2(.9993));
    // Coverage follows the continuous surface, not the discontinuous
    // detail normals on either side of a terrain material boundary.
    float density = texture(layers[7],uv).r * smoothstep(.15,.7,n.y);
    vec2 p = world * .038;
    vec2 phase = vec2(.0078125,-.00390625)*gloomTime;
    vec2 warp = sin(p.yx * 7. + sin(p*4.) + phase*6.2831853);
    float strands = texture(layers[6],p + .055*warp + phase).r;
    float pores = texture(layers[6],mat2(.8,.6,-.6,.8)*p*2.3 - phase*2. + .04*warp.yx).r;
    float shape = density + .08*(warp.x+warp.y) + .09*strands;
    float edge = max(.045, fwidth(shape));
    float cover = smoothstep(.38-edge,.38+edge,shape) * smoothstep(.10,.34,density);
    float lip = 1.-smoothstep(.0,.095+edge,abs(shape-.41));
    float vein = strands*.71 + pores*.35;
    vec3 tar = vec3(.021,.001,.009) + .14*rock;
    tar += vec3(.60,.005,.034)*(vein+lip*.54);
    return mix(rock,tar,cover);
}

void main()
{
    gl_FragDepth = gl_FragCoord.z;
    vec2 w = vAmbientOcclusionUv;
    vec3 n=normalize(vNormal);
    vec3 albedo;
    if (heightfield != 0) {
        vec4 surface = texture(layers[0],vAlbedoUv);
        albedo = surface.rgb;
        // Convert screen derivatives to a slope on the surface, in world units.
        vec3 dx = dFdx(surfacePosition), dy = dFdy(surfacePosition);
        vec3 across = cross(dy,n), along = cross(n,dx);
        float area = dot(dx,across);
        vec3 gradient = across*dFdx(surface.a) + along*dFdy(surface.a);
        float fade = 1.0 - smoothstep(.25,1.5,max(length(dx),length(dy)));
        if (abs(area) > 1e-9)
            n = normalize(n - gradient * (.065 * fade / area));
        if (liveTerrain != 0) resolveGround(albedo,n,dx,dy);
    } else {
        vec3 across = cross(dFdy(surfacePosition),n);
        vec3 along = cross(n,dFdx(surfacePosition));
        float orientation = sign(dot(dFdx(surfacePosition),across));
        across *= orientation;
        along *= orientation;
        GroundSample a = caveLayer(slots.x,vAlbedoUv,across,along);
        GroundSample b = caveLayer(slots.y,vSpmUv,across,along);
        GroundSample c = caveLayer(slots.z,vNormalUv,across,along);
        vec3 coverage = vec3(max(0.0,1.0-w.x-w.y),w);
        coverage *= .125 + vec3(a.height,b.height,c.height);
        coverage /= dot(coverage,vec3(1.0));
        albedo = a.color*coverage.x + b.color*coverage.y + c.color*coverage.z;
        vec3 slope = a.slope*coverage.x + b.slope*coverage.y + c.slope*coverage.z;
        n = normalize(n + .55*slope);
    }
    float sunlight = fieldVisibility(surfacePosition,normalize(vNormal),normalize(light));
    float ao = 1.0;
    if (heightfield == 0) storeGround(albedo,n,ao,sunlight);
    else if (ptCliffContact != 0) blendGround(albedo,n,sunlight,ao);
    vec3 lit = albedo * brightness * ao * fieldDiffuse(n,normalize(light),ambient,direct*sunlight);
    if (underground != 0) {
        // Broad fill from above, weaker bounce under the roof, no surface sun.
        float up = .5 + .5 * n.y;
        vec3 fill = mix(vec3(.20,.18,.23),vec3(.40,.53,.55),up);
        float relief = dot(n,vec3(-.58,.57,.58));
        lit = albedo * brightness * ao * fill * (1.0 + .38*relief);
        if (heightfield != 0 && hasGloom != 0) lit = gloomGround(lit,normalize(vNormal));
    }
    FragColor = vec4(mix(12.92*lit,1.055*pow(max(lit,vec3(0)),vec3(1.0/2.4))-.055,step(vec3(.0031308),lit)),1);
}
