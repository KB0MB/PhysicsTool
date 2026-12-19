#version 330 core
uniform mat4 camera, outlet[32];
uniform vec3 eye;
uniform bool spray;
uniform float time;
out vec2 uv;
out float phase, distanceToEye;

void main() {
    mat4 pose = outlet[gl_InstanceID/(spray ? 16 : 3)];
    phase = fract(dot(pose[3].xyz,vec3(.31,.19,.73)));
    float x = (gl_VertexID & 1) == 0 ? -1. : 1.;
    float t = float(gl_VertexID/2)/32.;
    // The lip projects along local +Z. Quadratic drop packs vertices at the bend.
    float wave = sin(phase*6.283185+time*(6.283185*943./4096.)-t*9.);
    float fall = 34.*t*t;
    float width = .87 + .35*t+.09*wave*t;
    float across = (x+2.*float(gl_InstanceID%3)-2.)/3.;
    float lip = 1.-smoothstep(0.,.145,t);
    vec3 p = vec3(across*width,.38-fall-.15*across*across+.07*wave+.17*lip,
        -.08+6.7*t+.19*t*wave-.39*across*across-.84*lip);
    uv = vec2(across,t);
    if (spray) {
        float seed = fract(float(gl_InstanceID%16)*.618+phase);
        float age = fract(seed*6.43+time*(6144./4096.));
        float side = seed*2.-1.;
        float y = gl_VertexID<2 ? -1. : 1.;
        p = vec3(side*(.62+.63*age),.18+age*(1.16-2.42*age),.30+age*1.18);
        p += vec3(.091*x,.11*y,.055*x)*(1.-age);
        uv = vec2(x,y);
    }
    vec4 world = pose*vec4(p,1.);
    distanceToEye = length(eye-world.xyz);
    gl_Position = camera*world;
}
