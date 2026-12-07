// Adapter for Ice Spear's terrain/water varyings; PhysicsTool supplies world vertices.
layout(location=0) in vec3 position;
layout(location=1) in vec3 normal;
layout(location=2) in vec2 fieldUv;
layout(location=3) in vec2 fieldCurrent;
out vec2 vWaterCurrent;
uniform mat4 fieldProjection;
uniform mat4 viewMatrix;
out vec2 vGridUv;
out vec3 vWorldPosition;
out vec3 vWorldNormal;
out vec3 vNormal;
out vec3 vWaterWorld;
out vec3 vWaterNormal;
out float vWaterDepth;
out float vLava;
void main() {
    vGridUv=fieldUv;
    vWorldPosition=vWaterWorld=position;
    vWorldNormal=vNormal=vWaterNormal=normalize(normal);
    vWaterDepth=fieldUv.x;
    vLava=fieldUv.y;
    vWaterCurrent=fieldCurrent;
    // Match the native actors' view-then-projection path at shared surfaces.
    gl_Position=fieldProjection*(viewMatrix*vec4(position,1.0));
}
