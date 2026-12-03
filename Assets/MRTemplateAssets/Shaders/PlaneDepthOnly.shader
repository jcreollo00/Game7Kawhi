// Depth-only pass for AR planes. Equivalent to the XR Interaction Toolkit sample's DepthOnly shader, plus an optional
// depth offset used by planes that can coincide with an AR Bounding Box face (for example a table top or couch seat).
Shader "Unlit/PlaneDepthOnly"
{
    Properties
    {
        // Depth offset (polygon offset factor and units). Non-zero values push the plane behind coplanar surfaces,
        // for example AR Bounding Box faces on table top and couch seat planes.
        _DepthOffsetFactor ("Depth Offset Factor", Float) = 0
        _DepthOffsetUnits ("Depth Offset Units", Float) = 0
    }
    SubShader
    {
        // Draw before AR Bounding Box visuals (Transparent), matching the other plane passes.
        Tags { "Queue"="Transparent-1" }

        Pass
        {
            ZWrite On
            ColorMask 0
            Offset [_DepthOffsetFactor], [_DepthOffsetUnits]
        }
    }
}
