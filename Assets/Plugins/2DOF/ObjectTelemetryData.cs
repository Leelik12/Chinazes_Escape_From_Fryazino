using UnityEngine;

namespace _2DOF
{
    // Неизменяемый снимок углов и ускорений одного физического такта.
    public readonly struct ObjectTelemetryData
    {
        public Vector3 Angles { get; }
        public Vector3 Velocity { get; }

        public ObjectTelemetryData(Vector3 angles, Vector3 velocity)
        {
            Angles = angles;
            Velocity = velocity;
        }

        internal void CopyTo(double[] values)
        {
            values[0] = Angles.x;
            values[1] = Angles.y;
            values[2] = Angles.z;
            values[3] = Velocity.x;
            values[4] = Velocity.y;
            values[5] = Velocity.z;
        }
    }
}
