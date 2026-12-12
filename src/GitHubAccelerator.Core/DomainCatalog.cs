using GitHubAccelerator.Core.Models;

namespace GitHubAccelerator.Core;

public static class DomainCatalog
{
    public static IReadOnlyList<DomainSpec> All { get; } = new[]
    {
        new DomainSpec("github.com", "网页、HTTPS 克隆、SSH(22)", DomainKind.Https,
            new[] { "140.82.112.3", "140.82.113.3", "140.82.114.3", "140.82.121.4", "20.205.243.166", "20.247.166.64" }),
        new DomainSpec("api.github.com", "API", DomainKind.Https,
            new[] { "140.82.112.6", "140.82.113.6", "140.82.116.6", "20.205.243.168" }),
        new DomainSpec("codeload.github.com", "zip/tar 下载", DomainKind.Https,
            new[] { "140.82.112.9", "140.82.113.9", "140.82.114.9", "20.247.166.65" }),
        new DomainSpec("github.githubassets.com", "网页静态资源", DomainKind.Https,
            new[] { "185.199.108.215", "185.199.109.215", "185.199.110.215", "185.199.111.215" }),
        new DomainSpec("avatars.githubusercontent.com", "用户头像", DomainKind.Https,
            new[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" }),
        new DomainSpec("camo.githubusercontent.com", "图片代理", DomainKind.Https,
            new[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" }),
        new DomainSpec("media.githubusercontent.com", "媒体文件", DomainKind.Https,
            new[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" }),
        new DomainSpec("user-images.githubusercontent.com", "用户图片", DomainKind.Https,
            new[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" }),
        new DomainSpec("objects.githubusercontent.com", "Release/归档/LFS 对象", DomainKind.Https,
            new[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" }),
        new DomainSpec("pkg-containers.githubusercontent.com", "Packages 容器", DomainKind.Https,
            new[] { "185.199.108.154", "185.199.109.154", "185.199.110.154", "185.199.111.154" }),
        new DomainSpec("raw.githubusercontent.com", "raw 文件（常被 SNI 阻断）", DomainKind.Https,
            new[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" }),
        new DomainSpec("gist.github.com", "Gist 网页（常被阻断）", DomainKind.Https,
            new[] { "140.82.112.3", "20.205.243.166" }),
        new DomainSpec("gist.githubusercontent.com", "Gist raw 内容", DomainKind.Https,
            new[] { "185.199.108.133", "185.199.109.133", "185.199.110.133", "185.199.111.133" }),
        new DomainSpec("ghcr.io", "GitHub Container Registry", DomainKind.Https,
            new[] { "20.205.243.164", "140.82.121.33" }),
        new DomainSpec("ssh.github.com", "SSH over 443", DomainKind.Ssh,
            new[] { "20.205.243.160", "140.82.112.35", "140.82.113.35", "140.82.114.35" }),
    };
}
