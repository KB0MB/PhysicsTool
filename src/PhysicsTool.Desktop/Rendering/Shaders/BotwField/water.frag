uniform float waterTime;
uniform sampler2D lavaEmission;
uniform sampler2D lavaNormal;
uniform bool hasLavaEmission, hasLavaNormal;
in vec3 vWaterWorld;
in vec3 vWaterNormal;
in float vWaterDepth;
in float vLava;
in vec2 vWaterCurrent;
float waveHash(vec2 p) {
    return fract(sin(dot(p,vec2(127.1,311.7)))*43758.5453);
}
float waveNoise(vec2 p) {
    vec2 i=floor(p),f=fract(p);f=f*f*(3.0-2.0*f);
    return mix(mix(waveHash(i),waveHash(i+vec2(1,0)),f.x),
               mix(waveHash(i+vec2(0,1)),waveHash(i+vec2(1,1)),f.x),f.y);
}
vec2 ripple(vec2 p,float frequency,float strength) {
    vec2 uv=p*frequency;
    float pixelFilter=1.0-smoothstep(0.25,1.5,max(fwidth(uv.x),fwidth(uv.y)));
    return (vec2(waveNoise(uv),waveNoise(uv+vec2(37.2,19.8)))*2.0-1.0)*strength*pixelFilter;
}
void main() {
    if(vLava>=0.5) {
        // World projection keeps the fissures continuous across liquid tiles.
        vec2 uv=vWaterWorld.xz/18.0;
        vec2 flow=vec2(0.006,-0.004)*waterTime;
        vec2 relief=hasLavaNormal ? texture(lavaNormal,uv*1.7-flow).rg*2.0-1.0 : vec2(0);
        vec2 molten=uv+flow+relief*0.025;
        float mask=hasLavaEmission ? texture(lavaEmission,molten).r : waveNoise(molten*8.0);
        float heat=sqrt(clamp(mask,0.0,1.0));
        vec3 crust=vec3(0.21,0.021,0.008)*(1.0+0.65*relief.y);
        vec3 glow=vec3(3.8,0.92,0.055)*heat+vec3(0.0,1.1,0.32)*heat*heat*heat;
        fragmentColor=vec4(crust+glow,1.0);
        return;
    }
    // Two staggered phases reset at zero weight, so neighboring currents can
    // turn at different rates without stretching the ripples over time.
    vec2 velocity=vWaterCurrent*64.0;
    velocity*=min(1.0,4.0/max(length(velocity),0.0001));
    float a=fract(waterTime/4.0), b=fract(a+0.5);
    vec2 p=vWaterWorld.xz;
    vec2 slope=mix(ripple(p-velocity*(4.0*a),0.65,0.072),
                   ripple(p-velocity*(4.0*b)+vec2(17.0,9.0),0.95,0.065),abs(2.0*a-1.0));
    vec3 N=normalize(vWaterNormal+vec3(-slope.x,0.0,-slope.y));
    vec3 V=normalize(cameraPosition-vWaterWorld);
    if(dot(N,V)<0.0) N=-N;
    float fresnel=0.02+0.98*pow(1.0-max(dot(N,V),0.0),5.0);
    // Screen-space scene reflection with a sky fallback outside the view.
    vec3 R=reflect(-V,N);
    vec3 sky=ptLinearColor(mix(vec3(0.53,0.66,0.70),vec3(0.19,0.39,0.53),smoothstep(0.0,0.85,R.y)));
    vec3 viewPos=(viewMatrix*vec4(vWaterWorld,1.0)).xyz;
    vec3 viewNormal=normalize(mat3(viewMatrix)*N);
    // Trace the broad surface normal. Ripple-scale ray changes made distant
    // reflections jump between unrelated geometry as the camera moved.
    vec3 reflectionNormal=normalize(vWaterNormal+vec3(-slope.x,0.0,-slope.y)*0.2);
    vec3 broadR=reflect(-V,reflectionNormal);
    vec4 reflection=iceReflection(viewPos+viewNormal*0.08,normalize(mat3(viewMatrix)*broadR));
    sky=mix(sky,reflection.rgb,reflection.a*0.65);
    float depth=max(vWaterDepth,0.0);
    float opticalDepth=depth/max(abs(dot(normalize(vWaterNormal),V)),0.08);
    // Use visible geometry for shore intersections as well as heightmap depth.
    if(iceSceneReady!=0) {
        vec2 screenUV=gl_FragCoord.xy/iceViewport;
        float sceneDepth=texture(iceSceneDepth,screenUV).r;
        if(sceneDepth<0.999999) {
            vec3 bed=iceReconstruct(screenUV,sceneDepth);
            vec3 geometricNormal=normalize(mat3(viewMatrix)*normalize(vWaterNormal));
            // The visible bed is authoritative; coarse heightfield depths can
            // underestimate the water column beside cliffs and placed meshes.
            depth=max(dot(viewPos-bed,geometricNormal),0.0);
            opticalDepth=length(viewPos-bed);
        }
    }
    vec3 water=ptLinearColor(mix(vec3(0.16,0.40,0.36),vec3(0.035,0.18,0.24),1.0-exp(-depth*0.12)));
    float diffuse=0.83+0.17*sunIntensity*max(dot(N,normalize(vec3(0.3,0.7,0.6))),0.0);
    vec3 color=mix(water*diffuse,sky,fresnel);
    vec3 H=normalize(V+normalize(vec3(0.3,0.7,0.6)));
    color+=ptLinearColor(vec3(0.65,0.62,0.52))*pow(max(dot(N,H),0.0),64.0)*0.18*sunIntensity;
    float shore=(1.0-smoothstep(0.05,0.65,depth))*smoothstep(0.0,0.06,depth);
    float crest=0.5+0.5*sin(depth*14.0-waterTime*1.7+sin(vWaterWorld.x*0.7+vWaterWorld.z*0.9));
    color=mix(color,ptLinearColor(vec3(0.67,0.77,0.72)),shore*crest*0.24);
    float opacity=1.0-exp(-opticalDepth*0.32);
    opacity=1.0-(1.0-opacity)*(1.0-fresnel);
    opacity*=smoothstep(0.0,0.08,depth);
    fragmentColor=vec4(color,opacity);
}
