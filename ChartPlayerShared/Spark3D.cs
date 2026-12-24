using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

public struct Spark3D
{
    public Vector3 Position;
    public Vector3 Velocity;
    public Color BaseColor;
    public float Life;
    public float MaxLife;
    public float Width;
}

public sealed class HighwaySparkPool : IDisposable
{
    private readonly Spark3D[] _sparks;
    private readonly VertexPositionColor[] _vertices;
    private readonly BasicEffect _effect;
    private readonly Random _rng = new();
    private int _activeCount;

    private const float Gravity = -14f;
    private const float Drag = 0.94f;
    private const float StreakSeconds = 0.035f;

    public HighwaySparkPool(GraphicsDevice device, int maxSparks = 512)
    {
        _sparks = new Spark3D[maxSparks];
        _vertices = new VertexPositionColor[maxSparks * 6];
        _effect = new BasicEffect(device)
        {
            VertexColorEnabled = true,
            LightingEnabled = false,
            TextureEnabled = false
        };
    }

    public void EmitNoteHit(Vector3 hitWorldPos, Color noteColor, int count = 18)
    {
        for (int i = 0; i < count && _activeCount < _sparks.Length; i++)
        {
            float azimuth = (float)(_rng.NextDouble() * Math.PI * 2.0);
            float spread = 1.6f + (float)_rng.NextDouble() * 3.8f;
            float up = 3.0f + (float)_rng.NextDouble() * 4.5f;
            float life = 0.18f + (float)_rng.NextDouble() * 0.28f;

            _sparks[_activeCount++] = new Spark3D
            {
                Position = hitWorldPos,
                Velocity = new Vector3(
                    MathF.Cos(azimuth) * spread,
                    up,
                    MathF.Sin(azimuth) * spread * 0.6f),
                BaseColor = noteColor,
                Life = life,
                MaxLife = life,
                Width = 0.025f + (float)_rng.NextDouble() * 0.02f
            };
        }
    }

    public void Update(float dt)
    {
        float frameDrag = MathF.Pow(Drag, dt * 60f);

        for (int i = _activeCount - 1; i >= 0; i--)
        {
            ref Spark3D s = ref _sparks[i];
            s.Life -= dt;

            if (s.Life <= 0f)
            {
                // Swap-remove keeps the array packed with zero allocations
                _sparks[i] = _sparks[--_activeCount];
                continue;
            }

            s.Velocity.X *= frameDrag;
            s.Velocity.Z *= frameDrag;
            s.Velocity.Y = s.Velocity.Y * frameDrag + Gravity * dt;
            s.Position += s.Velocity * dt;
        }
    }

    public void Draw(GraphicsDevice device, Matrix view, Matrix projection, Vector3 cameraPos)
    {
        if (_activeCount == 0)
            return;

        int v = 0;
        for (int i = 0; i < _activeCount; i++)
        {
            ref readonly Spark3D s = ref _sparks[i];
            float t = Math.Clamp(s.Life / s.MaxLife, 0f, 1f);

            // White-hot head fading into the note/string color at the tail
            Color head = Color.Lerp(s.BaseColor, Color.White, t * 0.75f) * t;
            Color tail = s.BaseColor * (t * 0.15f);

            Vector3 headPos = s.Position;
            Vector3 tailPos = s.Position - s.Velocity * StreakSeconds;
            Vector3 dir = headPos - tailPos;
            if (dir.LengthSquared() < 1e-6f)
                dir = Vector3.Up;

            Vector3 toCam = Vector3.Normalize(cameraPos - headPos);
            Vector3 side = Vector3.Normalize(Vector3.Cross(dir, toCam)) * (s.Width * (0.4f + 0.6f * t));

            Vector3 hL = headPos - side;
            Vector3 hR = headPos + side;
            Vector3 tL = tailPos - side * 0.35f;
            Vector3 tR = tailPos + side * 0.35f;

            _vertices[v++] = new VertexPositionColor(hL, head);
            _vertices[v++] = new VertexPositionColor(hR, head);
            _vertices[v++] = new VertexPositionColor(tR, tail);

            _vertices[v++] = new VertexPositionColor(hL, head);
            _vertices[v++] = new VertexPositionColor(tR, tail);
            _vertices[v++] = new VertexPositionColor(tL, tail);
        }

        BlendState prevBlend = device.BlendState;
        DepthStencilState prevDepth = device.DepthStencilState;
        RasterizerState prevRaster = device.RasterizerState;

        device.BlendState = BlendState.Additive;
        device.DepthStencilState = DepthStencilState.DepthRead;
        device.RasterizerState = RasterizerState.CullNone;

        _effect.View = view;
        _effect.Projection = projection;
        _effect.World = Matrix.Identity;

        foreach (EffectPass pass in _effect.CurrentTechnique.Passes)
        {
            pass.Apply();
            device.DrawUserPrimitives(PrimitiveType.TriangleList, _vertices, 0, _activeCount * 2);
        }

        device.BlendState = prevBlend;
        device.DepthStencilState = prevDepth;
        device.RasterizerState = prevRaster;
    }

    public void Dispose() => _effect.Dispose();
}
