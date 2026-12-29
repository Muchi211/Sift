(doc => {
  "use strict";
  const module = undefined;
  /*__READABILITY__*/

  // Keep short pages, search results and very large documents on the
  // lightweight path. Only inspect a detached copy of an article.
  const root = doc.querySelector("article, main, [role=main]") || doc.body;
  if (!root) return "";
  const fallback = () => root.outerHTML.slice(0, 3200000);
  try {
    const limit = 12000;
    if (doc.getElementsByTagName("*").length > limit ||
        root.textContent.length < 500 || root.textContent.length > 1200000 ||
        /^(www\.)?(google\.[a-z.]+|bing\.com|duckduckgo\.com)$/.test(doc.location?.hostname || ""))
      return fallback();

    const copy = doc.cloneNode(true);
    for (const node of copy.querySelectorAll("nav,aside,footer,script,style,iframe,embed,object,link,video,audio,source,img,picture,svg,template,noscript"))
      node.remove();
    const result = new Readability(copy, {
      maxElemsToParse: limit,
      disableJSONLD: true,
      charThreshold: 500
    }).parse();
    if (!result?.content || result.length < 500 || result.content.length > 3100000)
      return fallback();

    const heading = copy.createElement("title");
    heading.textContent = (result.title || doc.title || "").slice(0, 512);
    return "<html><head>" + heading.outerHTML + "</head><body>" + result.content + "</body></html>";
  } catch {
    return fallback();
  }
})
