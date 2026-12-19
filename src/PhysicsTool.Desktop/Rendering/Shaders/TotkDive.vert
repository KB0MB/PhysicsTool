#version 330 core
uniform mat4 camera, placement[32];
uniform vec2 settings[32];
uniform vec3 eye;
uniform bool dustPass;
uniform int dustCount;
uniform float time, dustSize, dustLife;
uniform sampler2D dustPath;
out vec2 plane;
flat out vec2 ring;
flat out float fade;

void main() {
    int index=dustPass ? gl_InstanceID/dustCount : gl_InstanceID;
    mat4 world = placement[index];
    ring = settings[index];
    if (dustPass) {
        float id=float(gl_InstanceID%dustCount);
        float phase=id/float(dustCount);
        float age=fract(time*30./dustLife+id*.618034);
        float count=float(textureSize(dustPath,0).x);
        float frame=fract(phase+time*ring.x/6.2831853)*count;
        vec3 p=mix(texelFetch(dustPath,ivec2(int(frame),0),0).xyz,
                   texelFetch(dustPath,ivec2(int(mod(frame+1.,count)),0),0).xyz,fract(frame));
        vec2 radial=p.xz*(ring.y>.5 ? 6.43 : 6.);
        vec4 center=world*vec4(radial,p.y*5.,1.);
        plane=vec2(gl_VertexID&1,gl_VertexID>>1)*2.-1.;
        // Offset in the view plane so even edge-on hoops have visible dust.
        vec3 right=normalize(vec3(camera[0].x,camera[1].x,camera[2].x));
        vec3 up=normalize(vec3(camera[0].y,camera[1].y,camera[2].y));
        float radius=dustSize*length(world[0].xyz)*(.62+age);
        gl_Position=camera*vec4(center.xyz+(plane.x*right+plane.y*up)*radius,1.);
        fade=sin(age*3.14159)*(1.-smoothstep(130.,360.,distance(center.xyz,eye)));
        return;
    }
    // The gate's local Z axis points down the course, including the upright start.
    plane = (vec2(gl_VertexID&1,gl_VertexID>>1)*2.-1.)*1.36;
    gl_Position = camera*world*vec4(plane*6.,0.,1.);
    fade = 1.-smoothstep(460.,1300.,distance(world[3].xyz,eye));
}
