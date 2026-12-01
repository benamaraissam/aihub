namespace McpStore.Api.Tests.Infrastructure.DemoData;

/// <summary>Skill packages used as test fixtures.</summary>
internal static class DemoSkills
{
    public static readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> All =
        new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
        {
            ["pdf-processing"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SKILL.md"] = """
                    ---
                    name: pdf-processing
                    description: Extract text and tables from PDF files, fill PDF forms and merge documents. Use when the user mentions a .pdf file or asks to produce one.
                    license: Apache-2.0
                    allowed-tools: Bash Read Write
                    metadata:
                      author: MCP Store Team
                      version: 1.2.0
                    ---
                    # PDF processing

                    ## Quick start
                    1. Extract text: `python scripts/extract_text.py input.pdf`
                    2. For scanned documents run OCR first (see references/ocr.md).
                    3. To fill forms use `python scripts/fill_form.py template.pdf data.json out.pdf`.

                    ## Guidelines
                    - Prefer `pdfplumber` for tables, `pypdf` for merging.
                    - Never rasterise unless text extraction fails.

                    """,
                ["scripts/extract_text.py"] = "#!/usr/bin/env python3\nimport sys\nfrom pypdf import PdfReader\n\nfor page in PdfReader(sys.argv[1]).pages:\n    print(page.extract_text() or '')\n",
                ["references/ocr.md"] = "# OCR\n\nUse `ocrmypdf input.pdf output.pdf --skip-text` before extraction.\n",
            },
            ["release-notes-writer"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SKILL.md"] = """
                    ---
                    name: release-notes-writer
                    description: Turn a list of merged pull requests or commits into polished, categorised release notes. Use when asked to write a changelog, release notes or "what's new".
                    license: MIT
                    metadata:
                      author: Alice Publisher
                    ---
                    # Release notes writer

                    Group changes into **Features**, **Fixes**, **Breaking changes** and **Internal**.
                    Lead with user-visible impact, link each item to its PR, and keep bullets under 20 words.
                    See references/template.md for the house format.

                    """,
                ["references/template.md"] = "## vX.Y.Z — YYYY-MM-DD\n\n### Features\n- ...\n\n### Fixes\n- ...\n",
            },
            ["sql-query-review"] = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["SKILL.md"] = """
                    ---
                    name: sql-query-review
                    description: Review SQL queries for correctness, performance and injection risks before they are executed against production databases.
                    license: MIT
                    allowed-tools: Read Grep
                    ---
                    # SQL query review

                    Check for: missing WHERE on UPDATE/DELETE, implicit cross joins, SELECT *, functions on indexed
                    columns, string concatenation of user input. Always propose the parameterised version.

                    """,
            },
        };
}
