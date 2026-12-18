namespace SpicaKg.UI;

// 封面显示角色：页面只按用途选角色，不再直接指定解码像素档位。
// 档位预算按“显示角色”收口：列表/网格只能使用 Thumb/Card，Hero 仅用于单张主视觉。
internal enum CoverRole
{
    // 96px：账号头像等极小圆图
    Avatar,
    // 128px：列表行、队列、搜索/侧栏缩略图
    Thumb,
    // 320px：网格卡片、页头封面、歌手头像、横幅小卡
    Card,
    // 512px：单张主视觉、黑胶大图；禁止在列表/网格中批量使用
    Hero,
}
