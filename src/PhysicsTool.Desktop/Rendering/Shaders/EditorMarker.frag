#version 330 core
in vec2 vAlbedoUv;
uniform sampler2D albedo;
uniform int linearScene;
uniform float selection;
out vec4 FragColor;
void main()
{
    vec2 edgePixels = min(vAlbedoUv, 1.0-vAlbedoUv) / max(fwidth(vAlbedoUv), vec2(0.000001));
    vec3 color;
    if (gl_FrontFacing) color = texture(albedo,vAlbedoUv).rgb;
    else
    {
        if (min(edgePixels.x, edgePixels.y) > 1.4) discard;
        color = vec3(.48,.85,.95);
    }
    color = mix(color, vec3(1,.65,.12), .5*selection);
    FragColor = vec4(linearScene != 0 ? pow(color,vec3(2.2)) : color,1);
}
