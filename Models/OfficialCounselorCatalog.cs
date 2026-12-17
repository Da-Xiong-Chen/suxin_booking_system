namespace CounselingBooking.Models;

public record OfficialCounselorProfile(string Name, string Title, string Specialty,
    string Description, string Initials, string Color, string ProfileUrl);

// 姓名、職稱與主題摘要依舒心官網團隊及個別介紹頁整理。
// 這份名單是真實公開團隊資料；系統產生的預約時段仍為本機展示排班。
public static class OfficialCounselorCatalog
{
    public static readonly OfficialCounselorProfile[] All = [
        new("劉素鳳", "所長／資深諮商心理師", "家庭與親密關係・情緒壓力・生涯探索",
            "所長／資深諮商心理師。諮商主題包括家庭與親密關係、情緒壓力及生涯探索。",
            "素鳳", "lavender", "https://suxinweb.com/boss/"),
        new("劉懿慧", "資深諮商心理師", "情緒壓力・人際關係・職涯發展",
            "資深諮商心理師。諮商主題包括情緒壓力、人際關係及職涯發展。",
            "懿慧", "rose", "https://suxinweb.com/liu/"),
        new("簡杏桂", "資深諮商心理師", "青少年支持・生涯規劃・情緒調適",
            "資深諮商心理師。諮商主題包括青少年支持、生涯規劃及情緒調適。",
            "杏桂", "sage", "https://suxinweb.com/jian/"),
        new("鄭素玉", "資深諮商心理師", "親密與人際關係・壓力因應・自我探索",
            "資深諮商心理師。諮商主題包括親密與人際關係、壓力因應及自我探索。",
            "素玉", "lavender", "https://suxinweb.com/zheng/"),
        new("蔡富傑", "資深諮商心理師", "職涯諮詢・成人議題・伴侶與家庭",
            "資深諮商心理師。諮商主題包括職涯諮詢、成人議題及伴侶與家庭。",
            "富傑", "rose", "https://suxinweb.com/tsai/"),
        new("劉璐琍", "資深諮商心理師", "自我成長・家庭溝通・情緒壓力",
            "資深諮商心理師。諮商主題包括自我成長、家庭溝通及情緒壓力。",
            "璐琍", "sage", "https://suxinweb.com/liu2/"),
        new("林儀甄", "諮商心理師", "自我與關係探索・失落支持・情緒調節",
            "諮商心理師。諮商主題包括自我與關係探索、失落支持及情緒調節。",
            "儀甄", "lavender", "https://suxinweb.com/lin-yi-zhen/"),
        new("林琬蓁", "諮商心理師", "悲傷失落・關係議題・創傷復原",
            "諮商心理師。諮商主題包括悲傷失落、關係議題及創傷復原。",
            "琬蓁", "rose", "https://suxinweb.com/lin-wan-zhen/"),
        new("吳郁儒", "諮商心理師", "情緒調適・人際互動・家庭關係",
            "諮商心理師。諮商主題包括情緒調適、人際互動及家庭關係。",
            "郁儒", "sage", "https://suxinweb.com/wu-yu-ru/"),
        new("高紹芬", "諮商心理師", "自我探索・職場壓力・伴侶溝通",
            "諮商心理師。諮商主題包括自我探索、職場壓力及伴侶溝通。",
            "紹芬", "lavender", "https://suxinweb.com/kao-shao-finn/"),
        new("謝亞倫", "諮商心理師", "家庭與親密關係・情緒壓力・生涯適應",
            "諮商心理師。諮商主題包括家庭與親密關係、情緒壓力及生涯適應。",
            "亞倫", "rose", "https://suxinweb.com/hsieh/")
    ];

    public static readonly string[] Names = All.Select(c => c.Name).ToArray();
    public static bool IsOfficial(string name) => Names.Contains(name, StringComparer.Ordinal);
    public static int OrderOf(string name) => Array.IndexOf(Names, name);
}
