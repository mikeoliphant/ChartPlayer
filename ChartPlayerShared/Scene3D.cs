using System;
using System.Drawing;
using System.Numerics;
using UILayout;

namespace ChartPlayer
{
    public class Scene3D : IDisposable
    {
        public Camera3D Camera { get; set; }

        /// <summary>Whether quads fade to black with their distance from the camera, from <see cref="FogStart"/> to
        /// <see cref="FogEnd"/>. All of a frame's quads get what's set when they have been added.</summary>
        public bool FogEnabled { get; set; }
        public float FogStart { get; set; }
        public float FogEnd { get; set; }

        // The highway is seen at a low angle: its images stay sharp across it
        const int Anisotropy = 4;

        struct Quad
        {
            public Texture Texture;
            public QuadVertex BottomLeft, TopLeft, TopRight, BottomRight;
        }

        readonly QuadBatch quadBatch;
        Quad[] quads = new Quad[1024];
        int numQuads;
        Texture anisotropicTexture;

        public Scene3D()
        {
            Camera = new Camera3D();
            Camera.Position = new Vector3(0, 0, 5);
            Camera.Forward = new Vector3(0, 0, -1);

            quadBatch = new QuadBatch(GpuLayout.Current.Host.Device, QuadBatch.MaxQuads);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    if (quadBatch != null)
                        quadBatch.Dispose();
                }

                disposedValue = true;
            }
        }

        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        public virtual void Stop()
        {
        }

        public virtual void Draw()
        {
            numQuads = 0;

            DrawQuads();

            Matrix4x4 view = Camera.GetViewMatrix();

            quadBatch.Begin(view * Camera.GetProjectionMatrix());

            for (int i = 0; i < numQuads; i++)
            {
                ref Quad quad = ref quads[i];

                Span<QuadVertex> vertices = quadBatch.AddQuad(quad.Texture);

                vertices[0] = WithFog(quad.BottomLeft, view);
                vertices[1] = WithFog(quad.TopLeft, view);
                vertices[2] = WithFog(quad.TopRight, view);
                vertices[3] = WithFog(quad.BottomRight, view);
            }

            quadBatch.End();

            // The scenes' images are all in one sheet, so the last texture is the only one. It changes with the UI's scale.
            if ((numQuads > 0) && (quads[numQuads - 1].Texture != anisotropicTexture))
            {
                anisotropicTexture = quads[numQuads - 1].Texture;

                AnisotropyHack.SetForLastTexture(Anisotropy);
            }
        }

        // Fades a corner to black by its distance in front of the camera. The colors are premultiplied: the alpha stays, so
        // what is behind is covered as much as before.
        QuadVertex WithFog(QuadVertex vertex, in Matrix4x4 view)
        {
            if (!FogEnabled)
                return vertex;

            float distance = -Vector3.Transform(vertex.Position, view).Z;
            float light = 1 - Math.Clamp((distance - FogStart) / (FogEnd - FogStart), 0, 1);

            UIColor color = vertex.Color;

            vertex.Color = new UIColor((byte)MathF.Round(color.R * light), (byte)MathF.Round(color.G * light),
                (byte)MathF.Round(color.B * light), color.A);

            return vertex;
        }

        public virtual void DrawQuads()
        {
        }

        public void DrawQuad(UIImage image, Vector3 bottomLeft, UIColor blColor, Vector3 topLeft, UIColor tlColor,
            Vector3 topRight, UIColor trColor, Vector3 bottomRight, UIColor brColor)
        {
            verts[0] = new QuadVertex
            {
                Position = bottomLeft,
                Color = blColor.NativeColor,
                TexturePosition = new Vector2((float)image.XOffset / (float)image.ActualWidth, (float)(image.YOffset + image.Height) / (float)image.ActualHeight)
            };
            verts[1] = new QuadVertex
            {
                Position = topLeft,
                Color = tlColor.NativeColor,
                TexturePosition = new Vector2((float)image.XOffset / (float)image.ActualWidth, (float)image.YOffset / (float)image.ActualHeight)
            };
            verts[2] = new QuadVertex
            {
                Position = topRight,
                Color = trColor.NativeColor,
                TexturePosition = new Vector2((float)(image.XOffset + image.Width) / (float)image.ActualWidth, (float)image.YOffset / (float)image.ActualHeight)
            };
            verts[3] = new QuadVertex
            {
                Position = bottomRight,
                Color = brColor.NativeColor,
                TexturePosition = new Vector2((image.XOffset + image.Width) / (float)image.ActualWidth, (float)(image.YOffset + image.Height) / (float)image.ActualHeight)
            };

            DrawQuad(image, verts);
        }

        public void DrawQuad(UIImage image, Rectangle srcRectangle, Vector3 bottomLeft, UIColor blColor, Vector3 topLeft, UIColor tlColor,
            Vector3 topRight, UIColor trColor, Vector3 bottomRight, UIColor brColor)
        {
            verts[0] = new QuadVertex
            {
                Position = bottomLeft,
                Color = blColor.NativeColor,
                TexturePosition = new Vector2((float)(image.XOffset + srcRectangle.Left) / (float)image.ActualWidth, (float)(image.YOffset + srcRectangle.Bottom) / (float)image.ActualHeight)
            };
            verts[1] = new QuadVertex
            {
                Position = topLeft,
                Color = tlColor.NativeColor,
                TexturePosition = new Vector2((float)(image.XOffset + srcRectangle.Left) / (float)image.ActualWidth, (float)(image.YOffset + srcRectangle.Top) / (float)image.ActualHeight)
            };
            verts[2] = new QuadVertex
            {
                Position = topRight,
                Color = trColor.NativeColor,
                TexturePosition = new Vector2((float)(image.XOffset + srcRectangle.Right) / (float)image.ActualWidth, (float)(image.YOffset + srcRectangle.Top) / (float)image.ActualHeight)
            };
            verts[3] = new QuadVertex
            {
                Position = bottomRight,
                Color = brColor.NativeColor,
                TexturePosition = new Vector2((image.XOffset + srcRectangle.Right) / (float)image.ActualWidth, (float)(image.YOffset + srcRectangle.Bottom) / (float)image.ActualHeight)
            };

            DrawQuad(image, verts);
        }

        QuadVertex[] verts = new QuadVertex[4];
        float[] xPercents = new float[4];
        float[] yPercents = new float[4];
        float[] xTexCoords = new float[4];
        float[] yTexCoords = new float[4];
        float[] blah = new float[4];
        private bool disposedValue;

        public void DrawNinePatch(UIImage image, int xCornerSize, int yCornerSize, Vector3 bottomLeft, Vector3 topLeft,
            Vector3 topRight, Vector3 bottomRight, UIColor color)
        {
            xPercents[0] = 0;
            xPercents[1] = (float)xCornerSize / (float)image.Width;
            xPercents[2] = 1.0f - xPercents[1];
            xPercents[3] = 1.0f;

            yPercents[0] = 0;
            yPercents[1] = (float)xCornerSize / (float)image.Width;
            yPercents[2] = 1.0f - xPercents[1];
            yPercents[3] = 1.0f;

            blah[0] = 0;
            blah[1] = 0.05f;
            blah[2] = 1.0f - blah[1];
            blah[3] = 1.0f;

            for (int x = 0; x < 4; x++)
            {
                xTexCoords[x] = ((float)image.XOffset + (xPercents[x] * (float)image.Width)) / (float)image.ActualWidth;
            }

            for (int y = 0; y < 4; y++)
            {
                yTexCoords[y] = ((float)image.YOffset + (yPercents[y] * (float)image.Height)) / (float)image.ActualHeight;
            }

            // Assumes that image is a parallelogram 
            Vector3 over = topRight - topLeft;
            Vector3 down = bottomLeft - topLeft;

            for (int x = 0; x < 3; x++)
            {
                for (int y = 0; y < 3; y++)
                {
                    // Bottom Left;
                    verts[0] = new QuadVertex
                    {
                        Position = topLeft + (over * blah[x]) + (down * blah[y + 1]),
                        Color = color.NativeColor,
                        TexturePosition = new Vector2(xTexCoords[x], yTexCoords[y + 1])
                    };

                    // Top left
                    verts[1] = new QuadVertex
                    {
                        Position = topLeft + (over * blah[x]) + (down * blah[y]),
                        Color = color.NativeColor,
                        TexturePosition = new Vector2(xTexCoords[x], yTexCoords[y])
                    };

                    // Top Right
                    verts[2] = new QuadVertex
                    {
                        Position = topLeft + (over * blah[x + 1]) + (down * blah[y]),
                        Color = color.NativeColor,
                        TexturePosition = new Vector2(xTexCoords[x + 1], yTexCoords[y])
                    };

                    // Bottom Right
                    verts[3] = new QuadVertex
                    {
                        Position = topLeft + (over * blah[x + 1]) + (down * blah[y + 1]),
                        Color = color.NativeColor,
                        TexturePosition = new Vector2(xTexCoords[x + 1], yTexCoords[y + 1])
                    };

                    DrawQuad(image, verts);
                }
            }
        }

        public void DrawQuad(UIImage image, QuadVertex[] vertices)
        {
            if (numQuads == quads.Length)
                Array.Resize(ref quads, quads.Length * 2);

            quads[numQuads++] = new Quad
            {
                Texture = image.Texture,
                BottomLeft = vertices[0],
                TopLeft = vertices[1],
                TopRight = vertices[2],
                BottomRight = vertices[3]
            };
        }
    }
}
