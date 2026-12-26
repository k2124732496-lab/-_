// 用 WPF 原生行内元素排版常用数学表达式，未知命令保留源码。
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Xiaosiyou {
    static class MathText {
        static readonly Dictionary<string,string> Symbols = new Dictionary<string,string> {
            {"alpha","α"},{"beta","β"},{"gamma","γ"},{"delta","δ"},{"epsilon","ε"},{"varepsilon","ϵ"},
            {"zeta","ζ"},{"eta","η"},{"theta","θ"},{"iota","ι"},{"kappa","κ"},{"lambda","λ"},{"mu","μ"},
            {"nu","ν"},{"xi","ξ"},{"omicron","ο"},{"pi","π"},{"rho","ρ"},{"sigma","σ"},{"tau","τ"},
            {"upsilon","υ"},{"phi","φ"},{"varphi","ϕ"},{"chi","χ"},{"psi","ψ"},{"omega","ω"},
            {"Gamma","Γ"},{"Delta","Δ"},{"Theta","Θ"},{"Lambda","Λ"},{"Xi","Ξ"},{"Pi","Π"},
            {"Sigma","Σ"},{"Upsilon","Υ"},{"Phi","Φ"},{"Psi","Ψ"},{"Omega","Ω"},
            {"sum","∑"},{"int","∫"},{"prod","∏"},{"partial","∂"},{"infty","∞"},{"nabla","∇"},
            {"to","→"},{"Rightarrow","⇒"},{"cdot","·"},{"times","×"},{"pm","±"},{"div","÷"},
            {"le","≤"},{"ge","≥"},{"leq","≤"},{"geq","≥"},{"neq","≠"},{"approx","≈"},{"in","∈"},
            {"sin","sin"},{"cos","cos"},{"tan","tan"},{"cot","cot"},{"sec","sec"},{"csc","csc"},
            {"det","det"},{"dim","dim"},{"tr","tr"},{"rank","rank"},{"arg","arg"},{"exp","exp"},
            {"min","min"},{"max","max"},{"lim","lim"},{"log","log"},{"ln","ln"},
            {"left",""},{"right",""},{"quad","　"},{"ldots","…"},{"cdots","⋯"}
        };
        static readonly Regex Token = new Regex(@"\\[a-zA-Z]+|\\.|[_^]|[^\\_^]+|\\");
        static readonly Regex Matrix = new Regex(@"\\begin\{([bpv]?matrix)\}([\s\S]*?)\\end\{\1\}");

        internal static string Symbol(string command) {
            string value;
            return Symbols.TryGetValue(command,out value) ? value : "\\"+command;
        }

        // 识别带嵌套大括号的参数；上下标也允许单字符和单个命令。
        static string Argument(string text, ref int pos, bool single) {
            while (pos < text.Length && Char.IsWhiteSpace(text[pos])) pos++;
            if (pos == text.Length) return null;
            int start = pos;
            if (text[pos] != '{') {
                if (!single) return null;
                if (text[pos++] == '\\') while (pos < text.Length && Char.IsLetter(text[pos])) pos++;
                return text.Substring(start,pos-start);
            }
            int level = 1;
            while (++pos < text.Length) {
                if (text[pos] == '{') level++;
                if (text[pos] == '}' && --level == 0) {
                    string value = text.Substring(start+1,pos-start-1);
                    pos++;
                    return value;
                }
            }
            return null;
        }

        public static TextBlock Layout(string text, double size, int depth = 0) {
            var block = new TextBlock { FontFamily=new FontFamily("Cambria Math"), Foreground=Theme.Ink,
                FontSize=size, VerticalAlignment=VerticalAlignment.Center, TextWrapping=TextWrapping.Wrap };
            if (depth > 10) { block.Text = text; return block; }
            int pos=0;
            while (pos < text.Length) {
                var token = Token.Match(text,pos);
                string word = token.Value;
                pos += word.Length;
                int end = pos;
                double small = Math.Max(10,size*.81);
                if (word == @"\begin") {
                    var matrix = Matrix.Match(text,token.Index);
                    if (matrix.Success && matrix.Index == token.Index) {
                        var grid = new Grid();
                        string[] rows = Regex.Split(matrix.Groups[2].Value.Trim(),@"\\\\");
                        for (int r=0;r<rows.Length;r++) {
                            grid.RowDefinitions.Add(new RowDefinition { Height=GridLength.Auto });
                            string[] cells=rows[r].Split('&');
                            for (int c=0;c<cells.Length;c++) {
                                if (grid.ColumnDefinitions.Count <= c) grid.ColumnDefinitions.Add(new ColumnDefinition { Width=GridLength.Auto });
                                var cell=Layout(cells[c].Trim(),size,depth+1);
                                cell.Margin=new Thickness(5,1,5,1);
                                cell.HorizontalAlignment=HorizontalAlignment.Center;
                                Grid.SetRow(cell,r); Grid.SetColumn(cell,c); grid.Children.Add(cell);
                            }
                        }
                        string name=matrix.Groups[1].Value;
                        string pair=name=="pmatrix" ? "()" : name=="bmatrix" ? "[]" : name=="vmatrix" ? "||" : "  ";
                        var row=new StackPanel { Orientation=Orientation.Horizontal };
                        row.Children.Add(new TextBlock { Text=pair[0].ToString(), FontSize=size*rows.Length, Foreground=Theme.Ink,VerticalAlignment=VerticalAlignment.Center });
                        row.Children.Add(grid);
                        row.Children.Add(new TextBlock { Text=pair[1].ToString(), FontSize=size*rows.Length, Foreground=Theme.Ink,VerticalAlignment=VerticalAlignment.Center });
                        block.Inlines.Add(new InlineUIContainer(row) { BaselineAlignment=BaselineAlignment.Center });
                        pos=matrix.Index+matrix.Length;
                        continue;
                    }
                } else if (word == @"\frac" || word == @"\dfrac" || word == @"\tfrac") {
                    string top=Argument(text,ref end,false);
                    string bottom=top==null ? null : Argument(text,ref end,false);
                    if (bottom != null) {
                        var fraction=new StackPanel { Margin=new Thickness(3,1,3,1) };
                        var numerator=Layout(top,small,depth+1);
                        var denominator=Layout(bottom,small,depth+1);
                        numerator.TextAlignment=denominator.TextAlignment=TextAlignment.Center;
                        fraction.Children.Add(numerator);
                        fraction.Children.Add(new Border { Height=1,Background=Theme.Ink });
                        fraction.Children.Add(denominator);
                        block.Inlines.Add(new InlineUIContainer(fraction) { BaselineAlignment=BaselineAlignment.Center });
                        pos=end; continue;
                    }
                } else if (word=="^" || word=="_" || word==@"\sqrt") {
                    string part=Argument(text,ref end,true);
                    if (part!=null) {
                        if (word==@"\sqrt") {
                            block.Inlines.Add("√(");
                            block.Inlines.Add(new InlineUIContainer(Layout(part,size,depth+1)) { BaselineAlignment=BaselineAlignment.Center });
                            block.Inlines.Add(")");
                        } else {
                            block.Inlines.Add(new InlineUIContainer(Layout(part,small,depth+1)) {
                                BaselineAlignment=word=="^" ? BaselineAlignment.Superscript : BaselineAlignment.Subscript });
                        }
                        pos=end; continue;
                    }
                }
                block.Inlines.Add(word.StartsWith("\\") ? Symbol(word.Substring(1)) : word);
            }
            return block;
        }
    }
}
