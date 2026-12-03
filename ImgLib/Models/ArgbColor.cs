namespace ImgLib.Models;

/// <summary>
/// 与具体 UI 或图像后端无关的 ARGB 颜色值，通道顺序固定为 Alpha、Red、Green、Blue。
/// </summary>
internal readonly record struct ArgbColor(byte A, byte R, byte G, byte B);
