#version 330 core
in vec2 uv;
flat in float phase, fade;
uniform float time;
out vec4 color;

float hash(vec2 p)
{
    vec3 q = fract(p.xyx*vec3(.1031,.1030,.0973));
    q += dot(q,q.yzx+33.33);
    return fract((q.x+q.y)*q.z);
}

float noise(vec2 p)
{
    vec2 i = floor(p);
    vec2 f = fract(p);
    f *= f*(3.-2.*f);
    return mix(mix(hash(i),hash(i+vec2(1.,0.)),f.x),
               mix(hash(i+vec2(0.,1.)),hash(i+vec2(1.)),f.x),f.y);
}

void main()
{
    float pulse = 1.+.075*sin(time*7.+phase)+.044*sin(time*13.-phase);
    vec2 p = uv;
    p.y /= pulse;
    vec2 flow = vec2(p.x*3.+phase,1.65*p.y-3.1*time);
    float tongues = noise(flow)+.35*noise(flow*2.4+vec2(0.,time));
    p.x += p.y*.22*(noise(flow*.64)-.5);
    float shape = abs(p.x)*1.6 + .63*p.y - .75*(tongues-.66);
    float base = smoothstep(-.2,.26,p.y+.16*tongues);
    float flame = base*(1.-smoothstep(.90,1.1,shape));
    float core = base*(1.-smoothstep(.37,.82,shape));
    vec2 radial = uv-vec2(0.,.57);
    float halo = exp(-1.75*dot(radial,radial))*pulse;
    vec3 radiance = vec3(1.,.26,.014)*flame + vec3(.42,.59,.23)*core;
    radiance += vec3(.33,.10,.016)*halo;
    color = vec4(radiance*fade,0.);
}
