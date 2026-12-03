using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ImgLib.UI.Services;

namespace ImgLib.UI.Tests.TestDoubles;

/// <summary>
/// 设置存储文件系统替身：以内存保存文件内容，并可注入创建目录、临时写入与替换发布故障，
/// 使故障注入测试在 Windows/macOS 上都能稳定复现，而不依赖特定平台的只读语义。
/// </summary>
internal sealed class InMemorySystemSettingsFileSystem : ISystemSettingsFileSystem
{
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>创建目录时抛异常，模拟安装/目标目录不可写。</summary>
    public bool FailOnCreateDirectory { get; set; }

    /// <summary>写入临时文件时抛异常，模拟磁盘写入失败。</summary>
    public bool FailOnWrite { get; set; }

    /// <summary>替换正式文件时抛异常，模拟替换/发布失败。</summary>
    public bool FailOnPublish { get; set; }

    /// <summary>记录被删除的路径，用于断言失败后临时文件被清理。</summary>
    public List<string> DeletedPaths { get; } = new();

    /// <summary>预置一个已存在的文件内容（如旧正式文件或损坏文件）。</summary>
    public void Seed(string path, string content) => _files[path] = content;

    /// <summary>指定路径是否仍有内容。</summary>
    public bool Contains(string path) => _files.ContainsKey(path);

    /// <summary>读取内存中的文件内容，不存在返回 null。</summary>
    public string? Read(string path) => _files.TryGetValue(path, out var value) ? value : null;

    /// <summary>当前内存中的全部路径。</summary>
    public IReadOnlyCollection<string> Paths => _files.Keys;

    public bool FileExists(string path) => _files.ContainsKey(path);

    public string ReadAllText(string path)
        => _files.TryGetValue(path, out var value)
            ? value
            : throw new FileNotFoundException(path);

    public void CreateDirectory(string path)
    {
        if (FailOnCreateDirectory)
            throw new IOException("模拟创建目录失败");
    }

    public void WriteTemporaryFile(string path, ReadOnlySpan<byte> content)
    {
        if (FailOnWrite)
            throw new IOException("模拟临时文件写入失败");

        _files[path] = Encoding.UTF8.GetString(content);
    }

    public void Publish(string temporaryPath, string destinationPath)
    {
        if (FailOnPublish)
            throw new IOException("模拟替换失败");

        if (!_files.TryGetValue(temporaryPath, out var content))
            throw new FileNotFoundException(temporaryPath);

        _files[destinationPath] = content;
        _files.Remove(temporaryPath);
    }

    public void Delete(string path)
    {
        DeletedPaths.Add(path);
        _files.Remove(path);
    }
}
