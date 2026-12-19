#version 330 core
in vec2 clip;
out vec4 color;
uniform mat4 inverseCamera;
uniform sampler2D sceneColor, sceneDepth;
uniform int lampCount, beamCount;
uniform vec3 lampOffset[8], lampTint[8];
uniform vec3 beamOrigin[24], beamAxis[24];
uniform float beamRadius[24];
uniform vec3 eye;

void main()
{
    ivec2 pixel = ivec2(gl_FragCoord.xy);
    vec3 base = texelFetch(sceneColor,pixel,0).rgb;
    float z = texelFetch(sceneDepth,pixel,0).r;
    vec4 view = inverseCamera * vec4(clip,2.*z-1.,1.);
    vec3 p = view.xyz / max(view.w,1.e-6);
    vec3 face = cross(dFdx(p),dFdy(p));
    face *= inversesqrt(max(dot(face,face),1.e-14));
    if (z >= 1.) { color = vec4(base,1.); return; }
    float distanceToEye = max(.001,length(p));
    vec3 ray = p/distanceToEye;
    // The local pyramid narrows from the base at y=102 to the upper chamber.
    vec3 local = p + eye - vec3(0.,102.,-20.);
    float wall = abs(local.x)+abs(local.z);
    float inside = 1.-smoothstep(172.,212.,wall + .87*max(local.y,0.));
    float bright = smoothstep(.54,.95,max(base.r,max(base.g,base.b)));
    vec3 lit = mix(base,base*vec3(.63,.55,.53)+vec3(.024,.014,.018),inside*(1.-bright));
    vec3 air = vec3(0.);
    for (int i=0;i<lampCount;i++) {
        vec3 offset = lampOffset[i];
        vec3 delta = offset-p;
        float d2 = dot(delta,delta);
        float falloff = max(0.,1.-d2/196.);
        float incidence = max(0.,dot(face,delta)*inversesqrt(max(.01,d2)));
        vec3 glow = lampTint[i] * falloff*falloff / (1.+d2*.19);
        lit += glow * (.22+.52*incidence) * (.18+base) * (1.-bright);
        float along = dot(ray,offset);
        vec3 r = offset - ray * along;
        if (along > 0. && along < distanceToEye+.06)
            air += lampTint[i]*.084*exp(-dot(r,r)*1.45);
    }
    for (int i=0;i<beamCount;i++) {
        // Closest points on two finite segments, clipped at the first
        // opaque surface along the view ray and the CPU-traced beam end.
        vec3 a = beamOrigin[i], v = beamAxis[i];
        float len = length(v);
        vec3 axis = v/len;
        float c = dot(ray,axis);
        float radius = beamRadius[i];
        float start = dot(a,ray);
        float u = clamp((start*c-dot(a,axis))/max(.00001,1.-c*c),0.,len);
        float t = clamp(start+c*u,0.,distanceToEye);
        u = clamp(dot(ray*t-a,axis),0.,len);
        vec3 gap = ray*t-(a+u*axis);
        float d2 = dot(gap,gap)/(radius*radius);
        if (d2 < 10.) {
            // Keep continuous scattering separate from the instanced motes.
            // Looking along the shaft increases the optical path length.
            float path = min(len/radius,2.*inversesqrt(max(.18,1.-c*c)));
            float core = 1.-smoothstep(.26,1.08,d2);
            float density = .125*core + .052*exp(-.47*d2);
            float scatter = 1.-exp(-path*density);
            air += mix(vec3(1.,.71,.32),vec3(1.,.94,.68),core) *
                scatter*smoothstep(0.,.35,t);
        }
        float spot = length(p-a-v)/radius;
        lit += vec3(1.,.79,.37)*(.4+base)*(.45*exp(-spot*spot*.55)+.10*exp(-.085*spot*spot));
    }
    float haze = 1.-exp(-distanceToEye*mix(.0006,.0032,inside));
    color = vec4(mix(lit,vec3(.77,.54,.31),haze*(1.-bright)) + air,1.);
}
