#version 330 core
uniform mat4 camera;
uniform vec3 eye;
uniform vec4 torches[64];
out vec2 uv;
flat out float phase, fade;

void main()
{
    vec4 fuel = torches[gl_InstanceID];
    vec3 delta = fuel.xyz-eye;
    float distanceToEye = length(delta);
    vec3 side = vec3(-delta.z,0.,delta.x);
    side *= inversesqrt(max(1.e-6,dot(side,side)));
    uv = vec2((gl_VertexID & 1) == 0 ? -2. : 2., gl_VertexID < 2 ? -1. : 3.);
    vec3 position = fuel.xyz + fuel.w*(side*uv.x + vec3(0.,uv.y,0.));
    gl_Position = camera*vec4(position,1.);
    phase = dot(fuel.xyz,vec3(.31,.17,.73));
    fade = (1.-smoothstep(210.,320.,distanceToEye))*exp(-.002*distanceToEye);
}
