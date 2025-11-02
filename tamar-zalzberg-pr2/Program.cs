// See https://aka.ms/new-console-template for more information
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace HtmlCrawlerExample
{
    #region HtmlElement
    public class HtmlElement
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public Dictionary<string, string> Attributes { get; set; } = new();
        public List<string> Classes { get; set; } = new();
        public string InnerHtml { get; set; } = string.Empty;

        public HtmlElement Parent { get; set; }
        public List<HtmlElement> Children { get; set; } = new();

        public HtmlElement() { }
        public HtmlElement(string name)
        {
            Name = name;
        }
        public IEnumerable<HtmlElement> Descendants()
        {
            var q = new Queue<HtmlElement>();
            q.Enqueue(this);
            while (q.Count > 0)
            {
                var cur = q.Dequeue();
                yield return cur;
                foreach (var c in cur.Children)
                    q.Enqueue(c);
            }
        }
        public IEnumerable<HtmlElement> Ancestors()
        {
            var cur = this.Parent;
            while (cur != null)
            {
                yield return cur;
                cur = cur.Parent;
            }
        }
    }
    #endregion

    #region HtmlHelper (Singleton)
    public sealed class HtmlHelper
    {
        private static readonly Lazy<HtmlHelper> _lazy = new(() => new HtmlHelper());
        public static HtmlHelper Instance => _lazy.Value;

        public string[] AllTags { get; private set; }
        public string[] SelfClosingTags { get; private set; }
        private readonly string[] _defaultAllTags = new[] { "html", "head", "body", "div", "span", "p", "a", "img", "br", "input", "meta", "link", "script", "style", "ul", "li", "ol", "table", "tr", "td", "th", "form", "label", "button", "h1", "h2", "h3", "h4", "h5", "h6" };
        private readonly string[] _defaultSelfClosing = new[] { "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "param", "source", "track", "wbr" };

        private HtmlHelper()
        {
            try
            {
                if (File.Exists("all_tags.json"))
                {
                    var t = File.ReadAllText("all_tags.json");
                    AllTags = JsonSerializer.Deserialize<string[]>(t) ?? _defaultAllTags;
                }
                else AllTags = _defaultAllTags;

                if (File.Exists("self_closing_tags.json"))
                {
                    var t = File.ReadAllText("self_closing_tags.json");
                    SelfClosingTags = JsonSerializer.Deserialize<string[]>(t) ?? _defaultSelfClosing;
                }
                else SelfClosingTags = _defaultSelfClosing;
            }
            catch
            {
                AllTags = _defaultAllTags;
                SelfClosingTags = _defaultSelfClosing;
            }
        }

        public bool IsKnownTag(string name) => !string.IsNullOrEmpty(name) && AllTags.Contains(name.ToLower());
        public bool IsSelfClosing(string name) => !string.IsNullOrEmpty(name) && SelfClosingTags.Contains(name.ToLower());
    }
    #endregion

    #region HtmlSerializer (parsing)
    public class HtmlSerializer
    {
        private static readonly HttpClient _http = new();

        public async Task<string> Load(string url)
        {
            var response = await _http.GetAsync(url);
            response.EnsureSuccessStatusCode();
            var html = await response.Content.ReadAsStringAsync();
            return html;
        }
        public HtmlElement Parse(string html)
        {
            if (html == null) throw new ArgumentNullException(nameof(html));
            var tokenPattern = new Regex("(<[^>]+>)|([^<]+)", RegexOptions.Compiled);
            var matches = tokenPattern.Matches(html);
            var root = new HtmlElement("document"); 
            var current = root;
            var stack = new Stack<HtmlElement>();
            stack.Push(root);

            foreach (Match m in matches)
            {
                var tagToken = m.Groups[1].Value; 
                var textToken = m.Groups[2].Value; 

                if (!string.IsNullOrWhiteSpace(tagToken))
                {
                    var tag = tagToken.Trim();
                    var closeMatch = Regex.Match(tag, "^<\\s*/\\s*([^\\>\\s]+)\\s *> $", RegexOptions.IgnorePatternWhitespace | RegexOptions.Compiled);
                    if (closeMatch.Success)
                    {
                        var closingName = closeMatch.Groups[1].Value.ToLower();
                        while (stack.Count > 1)
                        {
                            var top = stack.Pop();
                            if (top.Name != null && top.Name.ToLower() == closingName)
                            {
                                current = stack.Peek();
                                break;
                            }
                        }
                        continue;
                    }

                    var openMatch = Regex.Match(tag, "^<\\s*([^\\s>/]+)([^>]*)>$", RegexOptions.Compiled);
                    if (!openMatch.Success) continue;
                    var tagName = openMatch.Groups[1].Value;
                    var rest = openMatch.Groups[2].Value; 

                    var isExplicitSelfClosing = tag.EndsWith("/>");
                    var helper = HtmlHelper.Instance;
                    var isImplicitSelfClosing = helper.IsSelfClosing(tagName);
                    var isSelfClosing = isExplicitSelfClosing || isImplicitSelfClosing;

                    var element = new HtmlElement(tagName);

                    var attrPattern = new Regex("([\\w:-]+)(?:\\s*=\\s*(\"([^\"]*)\"|'([^']*)'|([^\\s\"'>]+)))?", RegexOptions.Compiled);
                    var attrMatches = attrPattern.Matches(rest);
                    foreach (Match am in attrMatches)
                    {
                        var aName = am.Groups[1].Value;
                        var aVal = am.Groups[3].Success ? am.Groups[3].Value : (am.Groups[4].Success ? am.Groups[4].Value : (am.Groups[5].Success ? am.Groups[5].Value : string.Empty));
                        element.Attributes[aName] = aVal;
                        if (aName.ToLower() == "id") element.Id = aVal;
                        if (aName.ToLower() == "class")
                        {
                            var classes = aVal.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                            element.Classes.AddRange(classes);
                        }
                    }

                    element.Parent = current;
                    current.Children.Add(element);

                    if (!isSelfClosing)
                    {
                        stack.Push(element);
                        current = element;
                    }
                }
                else if (!string.IsNullOrWhiteSpace(textToken))
                {
                    var txt = textToken.Trim();
                    if (!string.IsNullOrEmpty(txt))
                    {
                        if (string.IsNullOrEmpty(current.InnerHtml)) current.InnerHtml = txt;
                        else current.InnerHtml += " " + txt;
                    }
                }
            }

            return root;
        }
    }
    #endregion

    #region Selector and parsing
    public class Selector
    {
        public string TagName { get; set; }
        public string Id { get; set; }
        public List<string> Classes { get; set; } = new();

        public Selector Parent { get; set; }
        public Selector Child { get; set; }

        public static Selector Parse(string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return null;

            var parts = query.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var root = new Selector();
            var current = root;

            foreach (var part in parts)
            {
                var s = part.Trim();
                var tag = (string)null;
                var id = (string)null;
                var classes = new List<string>();

                var buffer = "";
                char mode = 't'; 
                for (int i = 0; i < s.Length; i++)
                {
                    var c = s[i];
                    if (c == '#')
                    {
                        if (mode == 't' && buffer.Length > 0) { tag = buffer; buffer = ""; }
                        mode = 'i';
                        continue;
                    }
                    if (c == '.')
                    {
                        if (mode == 't' && buffer.Length > 0) { tag = buffer; buffer = ""; }
                        if (mode == 'i' && buffer.Length > 0) { id = buffer; buffer = ""; }
                        mode = 'c';
                        continue;
                    }
                    buffer += c;
                }
                if (mode == 't' && buffer.Length > 0) tag = buffer;
                else if (mode == 'i' && buffer.Length > 0) id = buffer;
                else if (mode == 'c' && buffer.Length > 0) classes.Add(buffer);

                if (s.Contains('.'))
                {
                    var dotParts = Regex.Split(s, "\\.").Where(x => !string.IsNullOrEmpty(x)).ToArray();
                    if (dotParts.Length > 0)
                    {
                        var first = dotParts[0];
                        if (first.Contains('#'))
                        {
                            var split = first.Split('#');
                            if (!string.IsNullOrEmpty(split[0]) && HtmlHelper.Instance.IsKnownTag(split[0])) tag = split[0];
                            if (split.Length > 1) id = split[1];
                        }
                        else
                        {
                            if (HtmlHelper.Instance.IsKnownTag(first)) tag = first;
                        }
                        for (int k = 1; k < dotParts.Length; k++) if (!string.IsNullOrEmpty(dotParts[k])) classes.Add(dotParts[k]);
                    }
                }
                if (s.Contains('#') && s.Contains('.'))
                {
                }

                if (tag == null && !s.Contains('#') && !s.Contains('.') && HtmlHelper.Instance.IsKnownTag(s)) tag = s;

                current.TagName = tag;
                current.Id = id;
                current.Classes = classes;

                if (parts.Last() != part)
                {
                    var next = new Selector { Parent = current };
                    current.Child = next;
                    current = next;
                }
            }

            return root;
        }
    }
    #endregion

    #region Query Extensions
    public static class HtmlQueryExtensions
    {
        public static bool Matches(this HtmlElement el, Selector s)
        {
            if (s == null) return true; 
            if (!string.IsNullOrEmpty(s.TagName) && !string.Equals(el.Name, s.TagName, StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(s.Id) && !string.Equals(el.Id, s.Id, StringComparison.Ordinal)) return false;
            if (s.Classes != null && s.Classes.Count > 0)
            {
                foreach (var c in s.Classes)
                {
                    if (!el.Classes.Any(x => string.Equals(x, c, StringComparison.Ordinal))) return false;
                }
            }
            return true;
        }

        public static List<HtmlElement> Query(this HtmlElement root, string selectorString)
        {
            var selector = Selector.Parse(selectorString);
            var results = new List<HtmlElement>();
            var seen = new HashSet<HtmlElement>();
            if (selector == null) return results;

            QueryRecursive(root, selector, results, seen);
            return results;
        }

        private static void QueryRecursive(HtmlElement root, Selector selector, List<HtmlElement> results, HashSet<HtmlElement> seen)
        {
            var candidates = root.Descendants().Where(el => el.Matches(selector)).ToList();
            if (selector.Child == null)
            {
                foreach (var c in candidates)
                {
                    if (!seen.Contains(c))
                    {
                        seen.Add(c);
                        results.Add(c);
                    }
                }
            }
            else
            {
                foreach (var c in candidates)
                {
                    QueryRecursive(c, selector.Child, results, seen);
                }
            }
        }
    }
    #endregion

    #region Demo
    public static class Demo
    {
        public static async Task RunDemo()
        {
            var serializer = new HtmlSerializer();

            var sample = "<html><body><div id=\"container\"><div class=\"card\"><p class=\"text\">Hello</p></div></div></body></html>";
            var root = serializer.Parse(sample);

            var found = root.Query("div#container .text");
            Console.WriteLine($"Found {found.Count} elements for selector 'div#container .text'");

            // Example 2: load from URL (uncomment to use)
            // var html = await serializer.Load("https://example.com");
            // var rootFromSite = serializer.Parse(html);
            // var links = rootFromSite.Query("a");

            if (found.Count > 0)
                Console.WriteLine(found[0].InnerHtml);
        }

        public static async Task Main(string[] args)
        {
            await RunDemo();
        }
    }
    #endregion
}
