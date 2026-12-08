// Stands in for opengl32.dll, which Xbox lacks. wgpu-native imports WGL statically for its GL backend; the UWP host
// creates its wgpu instance with DX12 only, so these never run. They only have to resolve when webgpu.dll loads.
typedef void* HGLRC;
typedef void* HDC;
typedef int BOOL;

__declspec(dllexport) HGLRC __stdcall wglGetCurrentContext(void) { return 0; }
__declspec(dllexport) BOOL __stdcall wglDeleteContext(HGLRC context) { return 0; }
__declspec(dllexport) HGLRC __stdcall wglCreateContext(HDC dc) { return 0; }
__declspec(dllexport) BOOL __stdcall wglMakeCurrent(HDC dc, HGLRC context) { return 0; }
__declspec(dllexport) void* __stdcall wglGetProcAddress(const char* name) { return 0; }
