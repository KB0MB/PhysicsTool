#version 330 core
in vec2 vAlbedoUv;
in vec3 vWorldPosition;
in vec3 vNormal;
#ifdef GL_ES
precision highp sampler2DArray;
#endif
uniform sampler2DArray atlas;
uniform sampler2D grid;
uniform vec3 materialConfig[88];
uniform int rockLayer;
uniform vec3 light;
uniform float direct, selection;
out vec4 FragColor;

vec3 tileColor(int id, vec3 axes, vec3 dx, vec3 dy)
{
    vec3 cfg = materialConfig[clamp(id,0,87)];
    vec2 scale = cfg.yz * 1.6;
    vec3 c = vec3(0);
    if (axes.x > .001) c += axes.x * textureGrad(atlas, vec3(vWorldPosition.zy*scale,cfg.x), dx.zy*scale, dy.zy*scale).rgb;
    if (axes.y > .001) c += axes.y * textureGrad(atlas, vec3(vWorldPosition.xz*scale,cfg.x), dx.xz*scale, dy.xz*scale).rgb;
    if (axes.z > .001) c += axes.z * textureGrad(atlas, vec3(vWorldPosition.xy*scale,cfg.x), dx.xy*scale, dy.xy*scale).rgb;
    return c;
}
void main()
{
    vec3 n = normalize(vNormal);
    vec3 c;
    if (rockLayer >= 0) c = texture(atlas, vec3(vAlbedoUv,float(rockLayer))).rgb;
    else
    {
        ivec2 last = textureSize(grid,0)-1;
        vec3 cell = texelFetch(grid,ivec2(clamp(vAlbedoUv,0.0,1.0)*vec2(last)+0.5),0).rgb;
        ivec2 ids = ivec2(cell.rg*255.0+0.5);
        vec3 axes = pow(abs(n),vec3(4));
        axes /= max(axes.x+axes.y+axes.z,.00001);
        vec3 dx = dFdx(vWorldPosition), dy = dFdy(vWorldPosition);
        c = tileColor(cell.b == 1.0 ? ids.y : ids.x,axes,dx,dy);
        if (ids.x != ids.y && cell.b > 0.0 && cell.b < 1.0)
            c = mix(c,tileColor(ids.y,axes,dx,dy),cell.b);
    }
    c *= .68 + .32 * direct * max(0.0,dot(n,light));
    FragColor = vec4(mix(c,vec3(1,.65,.12),.45*selection),1);
}
