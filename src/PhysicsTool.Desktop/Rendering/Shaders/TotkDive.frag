#version 330 core
uniform float time;
uniform bool dustPass, hasBand, hasLetters;
uniform sampler2D bandMask, bandNoise, letters, dustImage;
in vec2 plane;
flat in vec2 ring;
flat in float fade;
out vec4 color;

float thread(float d, float w, float aa) {
    return (1.-smoothstep(w-aa,w+aa,abs(d)))*min(1.,2.*w/aa);
}

void main() {
    if (dustPass) {
        float spark=texture(dustImage,plane*.5+.5).r;
        color=vec4(.71,1.,.82,fade*min(1.,2.*spark));
        return;
    }
    float r = length(plane);
    float aa = max(.0005,fwidth(r)*.65);
    float d = r-1.;
    if (abs(d)>.35) discard;
    float a = atan(plane.y,plane.x);
    float t = time*ring.x;
    float f = ring.y;
    float sweep = a-t;
    float wave = sin(3.*sweep+.42*sin(5.*a+t));
    float ripple = sin(5.*a+2.*t);
    float arc = thread(d-.038*wave,.012,aa)*(.6+.4*ripple)
              + thread(d+.048*ripple,.009,aa)*(.64+.36*wave);
    float trail = exp(-abs(d)*13.)*(.54+.24*wave);
    float line = thread(d,.018,aa)+arc;
    float marks = smoothstep(.12,.55,cos(32.*sweep)) * thread(d+.075,.009,aa);
    float crown = thread(d-.133,.011,aa)*(.72+.28*cos(12.*sweep));
    // Stagger points along the outside of the hoop. Use periodic angles so
    // neither the wake nor the flecks jump at atan's branch cut.
    float orbit = a+t*.5;
    float radius = d-.134-.073*sin(11.*orbit+t);
    float speck = length(vec2(radius,sin(19.*orbit)*.052));
    float sparks = thread(speck,.007,aa)*smoothstep(-.5,1.,sin(7.*orbit-2.*t));
    float bright = line + .76*marks + f*crown + sparks;
    if (hasBand) {
        float u=sweep/6.2831853;
        vec2 st=vec2(.5+d*3.6,u*6.);
        vec2 flow=texture(bandNoise,vec2(u*3.+time*.073,d*2.-time*.12)).ra-.5;
        float mask=texture(bandMask,st+flow*.16).r;
        float veil=1.-smoothstep(.01,.138,abs(d));
        trail+=veil*(.13+.22*flow.x);
        bright=line*.86+veil*mask*1.6+f*crown;
        if (f>.5 && hasLetters) {
            float glyph=texture(letters,vec2((d-.122)*6.+.5,u*10.)).a;
            bright+=1.5*glyph*(1.-smoothstep(.052,.084,abs(d-.122)));
        }
    }
    vec3 mint = mix(vec3(.035,.91,.51),vec3(.52,1.,.15),.32+.22*wave+.42*f);
    vec3 rgb = mix(mint,vec3(.92,1.,.78),clamp(.8*bright,0.,1.));
    color = vec4(rgb,fade*min(1.,trail+bright));
}
