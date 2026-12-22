using System;
using System.Runtime.InteropServices;

namespace ChartPlayer
{
    /// <summary>
    /// Temporary: anisotropic filtering, straight through OpenGL, until ChartPlayer uses a UILayout with
    /// QuadBatch.MaxAnisotropy (0.2.0-preview.2). Then this file goes, and Scene3D sets that instead.
    /// </summary>
    static class AnisotropyHack
    {
        const uint GL_TEXTURE_2D = 0x0DE1;
        const uint GL_TEXTURE_MAX_ANISOTROPY = 0x84FE;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        delegate void TexParameteri(uint target, uint name, int value);

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        delegate uint GetError();

        static readonly TexParameteri texParameteri;
        static readonly GetError getError;

        static AnisotropyHack()
        {
            string library = OperatingSystem.IsWindows() ? "opengl32.dll" :
                OperatingSystem.IsMacOS() ? "/System/Library/Frameworks/OpenGL.framework/OpenGL" : "libGL.so.1";

            // Without it the highway is only blurrier
            if (!NativeLibrary.TryLoad(library, out IntPtr handle))
                return;

            if (NativeLibrary.TryGetExport(handle, "glTexParameteri", out IntPtr setParameter) &&
                NativeLibrary.TryGetExport(handle, "glGetError", out IntPtr error))
            {
                texParameteri = Marshal.GetDelegateForFunctionPointer<TexParameteri>(setParameter);
                getError = Marshal.GetDelegateForFunctionPointer<GetError>(error);
            }
        }

        /// <summary>Sets it for the texture drawn with last, which UILayout leaves bound. The texture keeps it.</summary>
        public static void SetForLastTexture(int maxAnisotropy)
        {
            if (texParameteri == null)
                return;

            texParameteri(GL_TEXTURE_2D, GL_TEXTURE_MAX_ANISOTROPY, maxAnisotropy);

            // Where it isn't supported that's an error, which UILayout's next check would throw for
            getError();
        }
    }
}
