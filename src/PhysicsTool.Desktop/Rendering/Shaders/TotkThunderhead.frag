#version 330 core
in vec2 clip;
out vec4 color;
uniform sampler2D sceneColor, sceneDepth, cloudPattern;
uniform mat4 inverseCamera, cloudSpace[2];
uniform int volumeCount;
uniform bool restored, hasClouds;
uniform float strikeFlash, rainAmount;
uniform vec3 eye, target;
uniform float time;

float hash(vec2 p) {
    vec3 n = fract(vec3(p.xyx)*vec3(.1031,.103,.0973));
    n += dot(n,n.yzx+33.33);
    return fract((n.x+n.y)*n.z);
}

// Interpolate neighbouring height slices instead of projecting the cloud
// along one direction (which elongates the noise when looking downwind).
float cloudNoise(vec3 p) {
    if (!hasClouds) return .53;
    vec2 offset = vec2(.37,.61);
    vec2 uv = p.xz + floor(p.y)*offset;
    float a = textureLod(cloudPattern,uv,1.).a;
    float b = textureLod(cloudPattern,uv+offset,1.).a;
    return mix(a,b,smoothstep(0.,1.,fract(p.y)));
}

// The quest removes the enclosing thundercloud; the two authored, thinner
// banks remain below the exposed islands. Integrate only in front of scene depth.
vec4 bank(mat4 local, vec3 ray, float limit, float jitter, float flash) {
    vec3 o = (local*vec4(eye,1.)).xyz;
    vec3 d = mat3(local)*ray;
    vec3 size = restored ? vec3(.55,.34,.58) : vec3(.67,1.04,.95);
    if (restored) o.y += .47;
    o /= size;
    d /= size;
    float a = max(dot(d,d),1.e-12);
    float b = dot(d,o);
    float disc = b*b-a*(dot(o,o)-1.);
    if (disc <= 0.) return vec4(0.);
    float start = max(0.,(-b-sqrt(disc))/a);
    float end = min(limit,(-b+sqrt(disc))/a);
    if (end <= start) return vec4(0.);
    float stepSize = (end-start)/20.;
    vec2 drift = time/4096.*vec2(-33.,19.);
    vec4 fog = vec4(0.);
    for (int i=0; i<20; i++) {
        float t = start+(float(i)+jitter)*stepSize;
        vec3 q = o+d*t;
        vec3 world = eye+ray*t;
        vec3 uv = world/vec3(540.,86.,540.);
        uv.xz += drift;
        float broad = cloudNoise(uv);
        vec2 curl = mat2(.8,-.6,.6,.8)*uv.xz;
        float fine = cloudNoise(vec3(curl.x,uv.y,curl.y)*2.31+broad*.11-vec3(drift.y,0.,drift.x));
        float mass = .64*broad+.36*fine;
        float edge = 1.-smoothstep(.22,1.,dot(q,q)+1.05*(.56-mass));
        float density = edge*smoothstep(.27,.76,mass+.06);
        float opacity = 1.-exp(-density*stepSize*(restored ? .013 : .009)*smoothstep(4.,60.,t));
        float light = clamp(.39+.48*q.y+.82*(fine-broad),0.,1.);
        vec3 cloud = restored ? mix(vec3(.52,.65,.76),vec3(.99,1.,1.),light)
                              : mix(vec3(.115,.165,.235),vec3(.55,.69,.73),light);
        if (flash>0.) {
            vec3 offset = ray*t-target-vec3(0.,64.,0.);
            cloud += vec3(.28,.31,.38)*flash*exp(-dot(offset,offset)/15900.);
        }
        fog += (1.-fog.a)*opacity*vec4(cloud,1.);
        if (fog.a>.99) break;
    }
    return fog;
}

void main() {
    ivec2 px = ivec2(gl_FragCoord.xy);
    vec3 scene = texelFetch(sceneColor,px,0).rgb;
    float z = texelFetch(sceneDepth,px,0).r;
    vec4 point = inverseCamera*vec4(clip,2.*z-1.,1.);
    vec3 ray = normalize(point.xyz);
    float limit = z>=1. ? 8000. : length(point.xyz)/max(point.w,1.e-6);
    float flash=strikeFlash;
    float storm=rainAmount;
    if (storm>0.) {
        float farFade = 1.-exp(-limit*.007);
        vec3 dark = scene*vec3(.60,.73,.86)+vec3(.018,.032,.052);
        if (z>=1.) {
            vec2 top = ray.xz/(abs(ray.y)+.31)+time/4096.*vec2(-34.,21.);
            float swirl = hasClouds ? textureLod(cloudPattern,top*.63,1.).a : .5;
            dark = mix(vec3(.37,.46,.53),vec3(.064,.097,.18),smoothstep(-.45,.75,ray.y));
            dark += .24*(swirl-.5);
        }
        scene = mix(scene,mix(dark,vec3(.33,.43,.50),.49*farFade),storm);
    }
    float jitter = .32+.36*hash(vec2(px));
    for (int i=0;i<volumeCount;i++) {
        vec4 fog = bank(cloudSpace[i],ray,limit,jitter,flash);
        scene = scene*(1.-fog.a)+fog.rgb;
    }
    if (flash>0.) {
        float distanceFade = 1.-smoothstep(110.,610.,length(target));
        float light = .12*distanceFade*storm;
        // The opaque receiver can hide the arc itself but still catches its light.
        if (z<1.) {
            vec3 delta = ray*limit-target;
            light += distanceFade*(.32+scene.g)*exp(-dot(delta,delta)/320.);
        }
        scene += flash*light*vec3(.69,.82,1.);
    }
    color = vec4(scene,1.);
}
