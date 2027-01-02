namespace Clio.Application;

/// <summary>由 User-Agent 推估裝置。User-Agent 由用戶端自行填寫，結果只供參考，不代表真實裝置。可由多個執行緒同時使用。</summary>
public interface IDeviceDetector
{
    /// <summary>規則版本，從 1 開始。相同輸入的結果改變時遞增，並隨工作階段保存。</summary>
    int RulesVersion { get; }

    /// <param name="userAgent">記錄中的原始值，空白可能記為 <c>+</c>。</param>
    /// <returns><see cref="DerivedState.Known"/> 或 <see cref="DerivedState.Unknown"/>，缺值由呼叫端處理。</returns>
    DeviceInfo Detect(string userAgent);
}
