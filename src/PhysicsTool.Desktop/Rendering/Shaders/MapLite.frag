#version 330 core
in vec3 vNormal;
in vec2 vAlbedoUv;
in vec3 vWorldPosition;
uniform sampler2D albedo, foliageMask;
uniform int textured, surface, cutout, translucent;
uniform vec3 light;
uniform vec4 tint;
uniform float selection, direct;
out vec4 FragColor;
void main()
{
    vec3 n = normalize(vNormal);
    vec4 c = tint;
    if (textured != 0 && surface == 0) c *= texture(albedo, vAlbedoUv);
    if (cutout == 2) c.a = texture(foliageMask, vAlbedoUv).a;
    if (cutout != 0 && c.a < 0.5) discard;
    if (translucent == 0) c.a = 1.0;
    if (surface == 1) c = vec4(mix(vec3(.40,.39,.35), vec3(.30,.43,.22), smoothstep(.55,.90,n.y)),1);
    if (surface >= 4 || (surface == 2 && vAlbedoUv.y >= .5)) {
        vec2 lavaUv = surface == 5 ? vAlbedoUv : vWorldPosition.xz/18.0;
        float heat = textured != 0 ? sqrt(texture(albedo,lavaUv).r) : .5;
        vec3 lava = mix(vec3(.44,.15,.075),vec3(1.0,.86,.43),heat);
        FragColor = vec4(mix(lava,vec3(1,.65,.12),.45*selection),1.0);
        return;
    }
    if (surface == 2) c = vec4(.12,.39,.43,.82);
    if (surface == 3) c = vec4(.65,.32,.10,.90);
    c.rgb *= .68 + .32 * direct * max(0.0,dot(n,light));
    FragColor = vec4(mix(c.rgb,vec3(1,.65,.12),.45*selection), c.a);
}
