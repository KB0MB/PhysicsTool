#version 330 core
uniform mat4 camera, placement[32];
uniform vec2 settings[32];
uniform vec3 eye;
uniform sampler2D cloudMotion;
uniform bool impostor;
uniform float time;
out vec3 exitPoint, worldRay;
flat out vec3 origin;
flat out float singlePuff;
flat out vec2 cloudView;

vec2 contour(ivec2 cell,int row) {
    return texelFetch(cloudMotion,ivec2(cell.y*16+(cell.x%16),row),0).xy;
}

void main() {
    if (impostor) {
        mat4 world=placement[gl_InstanceID];
        vec2 params=settings[gl_InstanceID];
        // The 16x16 atlas stores views, not a strip of temporal frames.
        // Interpolate the matching silhouettes as well as their images.
        vec3 center=world[3].xyz;
        float phase=params.x*6.2831853+time*30./params.y;
        center.xz+=vec2(-sin(phase),.53*cos(phase))*world[0].x*.055;
        vec3 dir=eye-center;
        dir/=max(.001,length(dir));
        float heading=atan(dir.z,dir.x+.000001)/6.2831853+params.x;
        cloudView=vec2(fract(heading)*16.,clamp(acos(clamp(dir.y,-1.,1.))*4.774648,0.,14.999));
        ivec2 cell=ivec2(cloudView);
        vec2 blend=fract(cloudView);
        // Twelve perimeter tracks and a centre. Reuse track zero to close
        // the fan rather than interpolating across the atlas boundary.
        int row=max(gl_VertexID-1,0)%12;
        vec2 pos=mix(mix(contour(cell,row),contour(cell+ivec2(1,0),row),blend.x),
                     mix(contour(cell+ivec2(0,1),row),contour(cell+ivec2(1,1),row),blend.x),blend.y);
        if (gl_VertexID==0) pos=vec2(0.);
        vec3 right=normalize(vec3(camera[0].x,camera[1].x,camera[2].x));
        vec3 up=normalize(vec3(camera[0].y,camera[1].y,camera[2].y));
        vec2 size=vec2(world[0].x,world[1].y);
        vec3 p=center+(right*pos.x*size.x+up*pos.y*size.y);
        exitPoint=vec3(pos,gl_VertexID==0 ? 0. : 1.);
        origin=vec3(params.x,size);
        worldRay=p-eye;
        singlePuff=1.;
        gl_Position=camera*vec4(p,1.);
        return;
    }
    const int corners[6] = int[6](0,1,2,2,1,3);
    int side = gl_VertexID/6;
    int corner = corners[gl_VertexID%6];
    float s = side%2 == 0 ? 1. : -1.;
    vec3 q = vec3((float(corner&1)*2.-1.)*s*settings[gl_InstanceID].y,
                  float(corner>>1)*2.-1.,s);
    exitPoint = side<2 ? q : side<4 ? q.zxy : q.yzx;
    mat4 world = placement[gl_InstanceID];
    singlePuff = settings[gl_InstanceID].x;
    origin = (inverse(world)*vec4(eye,1.)).xyz;
    vec4 p = world*vec4(exitPoint,1.);
    worldRay = p.xyz-eye;
    gl_Position = camera*p;
    gl_Position.z = min(gl_Position.z,gl_Position.w);
}
