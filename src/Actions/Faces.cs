namespace Loupedeck.T3RingsPlugin
{
    using System;

    // The action faces and the package symbols, drawn as SVG so they stay crisp on the ring (80 px),
    // the keypad (116 px) and the action editor (60 px).
    public static class Faces
    {
        public const String NewThread = "newThread";
        public const String Commit = "commit";
        public const String Push = "push";
        public const String PullRequest = "pullRequest";
        public const String Settings = "settings";

        // White glyphs on a 24x24 grid, used by the package symbols (`actionsymbols/*.svg`).
        public static String Glyph(String name) => name switch
        {
            NewThread => "<path d=\"M9 4H6.5A2.5 2.5 0 0 0 4 6.5v11A2.5 2.5 0 0 0 6.5 20h11a2.5 2.5 0 0 0 2.5-2.5V15\"/><path d=\"M18.6 4.8a1.6 1.6 0 0 1 2.2 2.2l-8 8-2.8.6.6-2.8 8-8z\"/>",
            Commit => "<path d=\"M5 13l5 5L20 6\"/>",
            Push => "<path d=\"M12 19V5M6 11l6-6 6 6M5 21h14\"/>",
            PullRequest => "<circle cx=\"7\" cy=\"6\" r=\"2.4\"/><circle cx=\"7\" cy=\"18\" r=\"2.4\"/><circle cx=\"18\" cy=\"18\" r=\"2.4\"/><path d=\"M7 8.4v7.2M18 15.6V12a4 4 0 0 0-4-4h-2\"/><path d=\"M10.5 9.5L12.5 8l-2-1.5\"/>",
            Settings => "<path d=\"M4 8h16M4 16h16\"/><circle cx=\"9\" cy=\"8\" r=\"2.2\"/><circle cx=\"15\" cy=\"16\" r=\"2.2\"/>",
            _ => "<circle cx=\"12\" cy=\"12\" r=\"7\"/>",
        };

        public static String Symbol(String name) =>
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"32\" height=\"32\" viewBox=\"0 0 32 32\"><g transform=\"translate(4 4)\" fill=\"none\" stroke=\"white\" stroke-width=\"2.1\" stroke-linecap=\"round\" stroke-linejoin=\"round\">{Glyph(name)}</g></svg>";

        // A full-bleed tile: the dark face, the accent glyph, and a result badge after a press.
        public static String Tile(Int32 pixels, String glyph, String tone, Boolean hold)
        {
            var badge = tone switch
            {
                "ok" => Badge("#2FB344", "<path d=\"M24.6 27.2l1.4 1.4 2.6-3\"/>"),
                "error" => Badge("#FF5A5F", "<path d=\"M24.2 24.2l4 4M28.2 24.2l-4 4\"/>"),
                "hold" => Badge("#F5A524", "<path d=\"M25.6 24v3.2M28.2 24v3.2\"/>"),
                _ => hold ? "<circle cx=\"27.4\" cy=\"27.4\" r=\"1.5\" fill=\"#F5A524\" fill-opacity=\"0.55\"/>" : "",
            };

            return "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"" + pixels + "\" height=\"" + pixels + "\" viewBox=\"0 0 32 32\">"
                + "<rect x=\"0.75\" y=\"0.75\" width=\"30.5\" height=\"30.5\" rx=\"7.5\" fill=\"#101114\" stroke=\"#2A2C33\" stroke-width=\"1.5\"/>"
                + "<g transform=\"translate(4 4)\" fill=\"none\" stroke=\"#9AA7FF\" stroke-width=\"2.1\" stroke-linecap=\"round\" stroke-linejoin=\"round\">" + Glyph(glyph) + "</g>"
                + badge
                + "</svg>";
        }

        private static String Badge(String color, String mark) =>
            $"<circle cx=\"26\" cy=\"26\" r=\"5\" fill=\"{color}\"/>"
            + $"<g fill=\"none\" stroke=\"#101114\" stroke-width=\"1.7\" stroke-linecap=\"round\" stroke-linejoin=\"round\">{mark}</g>";
    }
}

