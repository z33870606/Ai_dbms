using TableMint.Application.JobRoles;

namespace TableMint.Infrastructure.Tests.Persistence;

/// <summary>固定身分的「看頁面的人」：Admin 看得到全部頁面；Member(...) 只帶指定職務。</summary>
internal sealed class FixedViewer(PageViewer viewer) : IPageViewerContext
{
    public static FixedViewer Admin { get; } = new(new PageViewer(true, [], true));
    public static FixedViewer Member(params Guid[] roleIds) => new(new PageViewer(false, roleIds, false));
    public Task<PageViewer> GetAsync(CancellationToken token) => Task.FromResult(viewer);
}
