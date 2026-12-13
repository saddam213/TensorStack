using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

namespace TensorStack.FastFlowLM.Native
{
    /// <summary>
    /// What a native call calls back into while it runs.
    /// </summary>
    internal sealed unsafe class NativeCallback : IDisposable
    {
        private readonly CancellationToken _cancellationToken;
        private readonly Action<string> _textCallback;
        private GCHandle _handle;

        /// <summary>
        /// Initializes a new instance of the <see cref="NativeCallback"/> class.
        /// </summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <param name="textCallback">The callback that receives text.</param>
        public NativeCallback(CancellationToken cancellationToken, Action<string> textCallback = null)
        {
            _cancellationToken = cancellationToken;
            _textCallback = textCallback;
            _handle = GCHandle.Alloc(this);
        }

        /// <summary>
        /// Gets the value the native call hands back to the callbacks.
        /// </summary>
        public nint User => GCHandle.ToIntPtr(_handle);

        /// <summary>
        /// Gets the native callback that reports whether the call was cancelled.
        /// </summary>
        public static delegate* unmanaged[Cdecl]<nint, int> IsCancelled => &OnCancel;

        /// <summary>
        /// Gets the native callback that receives text.
        /// </summary>
        public static delegate* unmanaged[Cdecl]<nint, nint, void> Text => &OnText;


        /// <summary>
        /// Performs application-defined tasks associated with freeing, releasing, or resetting unmanaged resources.
        /// </summary>
        public void Dispose()
        {
            if (_handle.IsAllocated)
                _handle.Free();
        }


        /// <summary>
        /// Called by the native library with a piece of text.
        /// </summary>
        /// <param name="text">The text as UTF8.</param>
        /// <param name="user">The handle of the callback.</param>
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static void OnText(nint text, nint user)
        {
            try
            {
                var callback = (NativeCallback)GCHandle.FromIntPtr(user).Target;
                callback._textCallback?.Invoke(NativeApi.PtrToString(text));
            }
            catch (Exception)
            {
                // An exception must not cross into native code
            }
        }


        /// <summary>
        /// Called by the native library to ask whether the call was cancelled.
        /// </summary>
        /// <param name="user">The handle of the callback.</param>
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static int OnCancel(nint user)
        {
            try
            {
                var callback = (NativeCallback)GCHandle.FromIntPtr(user).Target;
                return callback._cancellationToken.IsCancellationRequested ? 1 : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }
}
