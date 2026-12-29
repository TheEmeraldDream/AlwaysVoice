// The desktop button's pixel character, dressed for the date. Uses only the PC's clock.
using System;
using System.Collections.Generic;
using System.Drawing;

static class Looks
{
    public static string[] For(DateTime day)
    {
        int m = day.Month, d = day.Day;
        if (m == 12 && d >= 27 || m == 1 && d <= 2) return NewYear;
        if (m == 12) return Santa;
        if (WeekOf(day, new DateTime(day.Year, 2, 14))) return Valentine;
        if (WeekOf(day, new DateTime(day.Year, 3, 17))) return Patrick;
        if (WeekOf(day, Easter(day.Year))) return Bunny;
        if (WeekOf(day, new DateTime(day.Year, 7, 4))) return July;
        if (WeekOf(day, new DateTime(day.Year, 10, 31))) return Halloween;
        if (WeekOf(day, Thanksgiving(day.Year))) return Thanks;
        if (m <= 2) return Snow;
        if (m == 4) return Umbrella;
        if (m >= 6 && m <= 8) return Sunny;
        return Plain;
    }

    public static bool Holiday(DateTime day)
    {
        string[] look = For(day);
        return look != Plain && look != Snow && look != Umbrella && look != Sunny;
    }

    // The seven days that end on the holiday.
    static bool WeekOf(DateTime day, DateTime holiday)
    {
        int left = (holiday - day.Date).Days;
        return left >= 0 && left < 7;
    }

    // Fourth Thursday of November.
    public static DateTime Thanksgiving(int year)
    {
        var first = new DateTime(year, 11, 1);
        return first.AddDays((DayOfWeek.Thursday - first.DayOfWeek + 7) % 7 + 21);
    }

    // Western Easter Sunday, by the anonymous Gregorian method.
    public static DateTime Easter(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100;
        int h = (19 * a + b - b / 4 - (b - (b + 8) / 25 + 1) / 3 + 15) % 30;
        int l = (32 + 2 * (b % 4) + 2 * (c / 4) - h - c % 4) % 7;
        int n = h + l - 7 * ((a + 11 * h + 22 * l) / 451) + 114;
        return new DateTime(year, n / 31, n % 31 + 1);
    }

    // Each character below is one 3 x 3 pixel square, 18 across and 18 down.
    public static readonly Dictionary<char, Color> Colors = new Dictionary<char, Color> {
        { 'o', Color.FromArgb(217, 119, 87) },
        { 'k', Color.FromArgb(24, 26, 32) },
        { 'w', Color.FromArgb(244, 241, 234) },
        { 'r', Color.FromArgb(200, 44, 56) },
        { 'g', Color.FromArgb(63, 158, 87) },
        { 'd', Color.FromArgb(30, 94, 52) },
        { 'y', Color.FromArgb(245, 190, 66) },
        { 'b', Color.FromArgb(72, 130, 220) },
        { 'n', Color.FromArgb(38, 58, 120) },
        { 'p', Color.FromArgb(240, 130, 170) },
        { 'v', Color.FromArgb(120, 80, 170) },
        { 's', Color.FromArgb(150, 200, 235) },
        { 'a', Color.FromArgb(235, 130, 40) },
        { 'e', Color.FromArgb(150, 155, 165) },
        { 'l', Color.FromArgb(52, 66, 104) } };

    public static readonly string[] Plain = {
        "                  ",
        "                  ",
        "                  ",
        "                  ",
        "                  ",
        "                  ",
        "                  ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "   ookooooookoo   ",
        "   ookooooookoo   ",
        " oooooooooooooooo ",
        " oooooooooooooooo ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "    o o    o o    ",
        "    o o    o o    ",
        "                  " };

    static readonly string[] NewYear = {
        "        yy        ",
        "    b   bb     g  ",
        " y     pppp       ",
        "       bbbb  p    ",
        "   r  pppppp      ",
        "      bbbbbb    y ",
        "g     yyyyyy  b   ",
        "   oooooooooooo   ",
        "  boooooooooooo   ",
        "   ookooooookoo r ",
        "   ookooooookoo   ",
        " oooooooooooooooo ",
        " oooooooooooooooo ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "    o o    o o    ",
        "    o o    o o    ",
        "                  " };

    static readonly string[] Valentine = {
        "                  ",
        "      rr  rr      ",
        "     rprrrrrr     ",
        "     rrrrrrrr     ",
        "      rrrrrr      ",
        "       rrrr       ",
        "        rr        ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "   ookooooookoo   ",
        "   ookooooookoo   ",
        " oopoooooooooopoo ",
        " oooooooooooooooo ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "    o o    o o    ",
        "    o o    o o    ",
        "                  " };

    static readonly string[] Patrick = {
        "                  ",
        "     gggggggg     ",
        "     gggggggg     ",
        "     gggggggg     ",
        "     kkkyykkk     ",
        "     gggggggg     ",
        "   dddddddddddd   ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "   ookooooookoo   ",
        "   ookooooookoo   ",
        " oooooooooooooooo ",
        " oooooooooooooooo ",
        "   gggggddggggg   ",
        "   oooooooooooo   ",
        "    o o    o o    ",
        "    o o    o o    ",
        "                  " };

    static readonly string[] Bunny = {
        "    ww      ww    ",
        "    wp      pw    ",
        "    wp      pw    ",
        "    wp      pw    ",
        "    wp      pw    ",
        "    wp      pw    ",
        "    ww      ww    ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "   ookooooookoo   ",
        "   ookooooookoo   ",
        " oooooooppooooooo ",
        " ooooooowwooooooo ",
        "   ooooowwooooo   ",
        "   oooooooooooo   ",
        "    o o    o o    ",
        "    o o    o o    ",
        "                  " };

    static readonly string[] July = {
        "                  ",
        "     rrwwrrww     ",
        "     rrwwrrww     ",
        "     rrwwrrww     ",
        "     nnnnnnnn     ",
        "     nwnnwnnw     ",
        "   rrrrrrrrrrrr   ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "   ookooooookoo   ",
        "   ookooooookoo   ",
        " oooooooooooooooo ",
        " oooooooooooooooo ",
        "   rrwwrrwwrrww   ",
        "   oooooooooooo   ",
        "    o o    o o    ",
        "    o o    o o    ",
        "                  " };

    static readonly string[] Halloween = {
        "          vv      ",
        "         vvv      ",
        "        vvvv      ",
        "       vvvvv      ",
        "       aayaa      ",
        "      vvvvvvv     ",
        "  vvvvvvvvvvvvvv  ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "   ookooooookoo   ",
        "   ookooooookoo   ",
        " oooooooooooooooo ",
        " oooookokokkooooo ",
        "   ooookokooooo   ",
        "   oooooooooooo   ",
        "    o o    o o    ",
        "    o o    o o    ",
        "                  " };

    static readonly string[] Thanks = {
        "       rrrr       ",
        "   yy  rrrr  yy   ",
        "  yyyy rrrr yyyy  ",
        "  yyyyaarraayyyy  ",
        " rr yyaarraayy rr ",
        " rrrryaarraayrrrr ",
        "  rrrraarraarrrr  ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "   ookooooookoo   ",
        "   ookooooookoo   ",
        " oooooooyyooooooo ",
        " oooooooyyooooooo ",
        "   oooooorooooo   ",
        "   oooooooooooo   ",
        "    o o    o o    ",
        "    o o    o o    ",
        "                  " };

    static readonly string[] Santa = {
        "                  ",
        "         rrrr     ",
        "       rrrrrrr    ",
        "     rrrrrrrrww   ",
        "     rrrrrrr ww   ",
        "   wwwwwwwwwwww   ",
        "   wwwwwwwwwwww   ",
        "   oooooooooooo   ",
        "   oooooooooooo   ",
        "   ookooooookoo   ",
        "   ookooooookoo   ",
        " oowwwwwwwwwwwwoo ",
        " oowwwwwrrwwwwwoo ",
        "   owwwwwwwwwwo   ",
        "   oowwwwwwwwoo   ",
        "    o o    o o    ",
        "    o o    o o    ",
        "                  " };

    static readonly string[] Umbrella = {
        "       bbbb       ",
        "     bbssbbbb    s",
        "s  bbbssbbbbbbb   ",
        "  bbbbbbbbbbbbbbe ",
        "  b  bb  bb  b be ",
        "                e ",
        "s               e ",
        "   oooooooooooo e ",
        " s oooooooooooo e ",
        "   ookooooookoo e ",
        "   ookooooookoo e ",
        " oooooooooooooooe ",
        " oooooooooooooooo ",
        "   oooooooooooo   ",
        "s  oooooooooooo   ",
        "  s o o    o o    ",
        "    o o    o o    ",
        "                  " };

    static readonly string[] Snow = {
        "        ww    w   ",
        " w      ww        ",
        "      bbbbbb   w  ",
        "   w bbbbbbbb     ",
        "     bbbbbbbb     ",
        "   wwwwwwwwwwww  w",
        "   wwwwwwwwwwww   ",
        "w  oooooooooooo   ",
        "   oooooooooooo w ",
        "   ookooooookoo   ",
        "   ookooooookoo   ",
        " oooooooooooooooo ",
        " oorrrrrrrrrrrroo ",
        "   rrrrrrrrrrrr   ",
        "   oooooooorroo   ",
        " w  o o    wwo    ",
        "    o o    o o    ",
        "         w        " };

    static readonly string[] Sunny = {
        "               y  ",
        "              yyy ",
        "             yyyyy",
        "              yyy ",
        "               y  ",
        "                  ",
        "                  ",
        "   oooooooooooo   ",
        "  wwwwwwwwwwwwww  ",
        "   ollwloolwllo   ",
        "   olllloollllo   ",
        " oooolloooolloooo ",
        " oooooooooooooooo ",
        "   oooookkooooo   ",
        "   oooooooooooo   ",
        "    o o    o o    ",
        "    o o    o o    ",
        "                  " };
}
