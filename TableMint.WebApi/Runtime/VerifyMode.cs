namespace TableMint.WebApi.Runtime;

/// <summary>
/// 驗證環境的開關：只有開了 Authentication:BypassAuth（限 Development／Testing，免登入）時，
/// 前端才出現示範身分切換，後端才接受 /api/demo/identities。正式環境（登入模式）一律關閉。
/// </summary>
public sealed record VerifyMode(bool DemoIdentities);
