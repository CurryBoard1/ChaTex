using System.IO;
using System.Xml;
using ICSharpCode.AvalonEdit.Highlighting;
using ICSharpCode.AvalonEdit.Highlighting.Xshd;

namespace ChaTex.Syntax;

/// <summary>Resaltado de sintaxis de Luau para AvalonEdit.</summary>
internal static class LuauSyntax
{
    private static IHighlightingDefinition? _definition;

    public static IHighlightingDefinition Definition
    {
        get
        {
            if (_definition is null)
            {
                using var reader = XmlReader.Create(new StringReader(Xshd));
                _definition = HighlightingLoader.Load(reader, HighlightingManager.Instance);
            }
            return _definition;
        }
    }

    private const string Xshd = """
        <SyntaxDefinition name="Luau" extensions=".luau;.lua" xmlns="http://icsharpcode.net/sharpdevelop/syntaxdefinition/2008">
          <Color name="Comment" foreground="#636D83" fontStyle="italic" />
          <Color name="String" foreground="#A6E3A1" />
          <Color name="Escape" foreground="#89DDFF" />
          <Color name="Number" foreground="#F78C6C" />
          <Color name="Keyword" foreground="#C792EA" />
          <Color name="Constant" foreground="#FF9CAC" />
          <Color name="Builtin" foreground="#82AAFF" />
          <Color name="Library" foreground="#89DDFF" />
          <Color name="Function" foreground="#FFCB6B" />

          <RuleSet>
            <Span color="Comment" multiline="true">
              <Begin>--\[=*\[</Begin>
              <End>\]=*\]</End>
            </Span>
            <Span color="Comment">
              <Begin>--</Begin>
            </Span>

            <Span color="String" multiline="true">
              <Begin>\[=*\[</Begin>
              <End>\]=*\]</End>
            </Span>
            <Span color="String">
              <Begin>"</Begin>
              <End>"</End>
              <RuleSet>
                <Span color="Escape" begin="\\" end="." />
              </RuleSet>
            </Span>
            <Span color="String">
              <Begin>'</Begin>
              <End>'</End>
              <RuleSet>
                <Span color="Escape" begin="\\" end="." />
              </RuleSet>
            </Span>
            <Span color="String">
              <Begin>`</Begin>
              <End>`</End>
              <RuleSet>
                <Span color="Escape" begin="\\" end="." />
                <Span color="Escape" begin="\{" end="\}" />
              </RuleSet>
            </Span>

            <Keywords color="Keyword">
              <Word>and</Word>
              <Word>break</Word>
              <Word>continue</Word>
              <Word>do</Word>
              <Word>else</Word>
              <Word>elseif</Word>
              <Word>end</Word>
              <Word>export</Word>
              <Word>for</Word>
              <Word>function</Word>
              <Word>if</Word>
              <Word>in</Word>
              <Word>local</Word>
              <Word>not</Word>
              <Word>or</Word>
              <Word>repeat</Word>
              <Word>return</Word>
              <Word>then</Word>
              <Word>type</Word>
              <Word>until</Word>
              <Word>while</Word>
            </Keywords>

            <Keywords color="Constant">
              <Word>true</Word>
              <Word>false</Word>
              <Word>nil</Word>
              <Word>self</Word>
            </Keywords>

            <Keywords color="Builtin">
              <Word>print</Word>
              <Word>warn</Word>
              <Word>error</Word>
              <Word>assert</Word>
              <Word>pcall</Word>
              <Word>xpcall</Word>
              <Word>require</Word>
              <Word>pairs</Word>
              <Word>ipairs</Word>
              <Word>next</Word>
              <Word>select</Word>
              <Word>tostring</Word>
              <Word>tonumber</Word>
              <Word>typeof</Word>
              <Word>setmetatable</Word>
              <Word>getmetatable</Word>
              <Word>rawget</Word>
              <Word>rawset</Word>
              <Word>rawequal</Word>
              <Word>rawlen</Word>
              <Word>unpack</Word>
              <Word>newproxy</Word>
              <Word>gcinfo</Word>
            </Keywords>

            <Keywords color="Library">
              <Word>math</Word>
              <Word>string</Word>
              <Word>table</Word>
              <Word>coroutine</Word>
              <Word>os</Word>
              <Word>bit32</Word>
              <Word>utf8</Word>
              <Word>buffer</Word>
              <Word>debug</Word>
              <Word>vector</Word>
              <Word>task</Word>
            </Keywords>

            <Rule color="Function">\b[A-Za-z_][A-Za-z0-9_]*(?=\s*\()</Rule>

            <Rule color="Number">\b0[xX][0-9a-fA-F_]+\b|\b0[bB][01_]+\b|\b[0-9][0-9_]*(\.[0-9_]*)?([eE][+-]?[0-9]+)?\b</Rule>
          </RuleSet>
        </SyntaxDefinition>
        """;
}
