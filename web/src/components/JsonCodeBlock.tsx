import { type ReactNode } from 'react';
import { cn } from '@/lib/utils';

/**
 * Dracula Pro in its two shipped halves: the dark palette (#22212c, the one an editor screenshot
 * carries) and its light twin, Alucard (#f5f5f5). The block follows the page theme the way the rest
 * of the landing does - a code sample is supposed to look like the editor the visitor reads it in,
 * and Dracula Pro already answers that question by pairing every token with a light-mode value
 * rather than by dimming the dark one.
 *
 * The pairing is what keeps it legible on both themes: token for token, each color below clears
 * 4.5:1 on its own background (#ffff80 strings and #80ffea keys reach 13:1 on the dark panel, and
 * the same roles in Alucard - #846e15 and #036a96 on #f5f5f5 - clear 4.5:1 and 5.5:1). The one
 * Dracula color that does not survive the dark background is the comment grey, #7970a9 at 3.6:1,
 * which is why no token here maps to it.
 */
const PANEL = 'border-[#dddddd] bg-[#f5f5f5] text-[#1f1f1f] dark:border-[#373446] dark:bg-[#22212c] dark:text-[#f8f8f2]';

/** Dracula Pro's JSON roles: object keys in the type color, values in string, literals in number. */
const TOKEN_COLORS = {
  key: 'text-[#036a96] dark:text-[#80ffea]',
  string: 'text-[#846e15] dark:text-[#ffff80]',
  literal: 'text-[#644ac9] dark:text-[#9580ff]',
};

const TOKEN =
  /(?<key>"(?:[^"\\]|\\.)*?")(?<colon>\s*:)|(?<string>"(?:[^"\\]|\\.)*?")|(?<literal>-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?|true|false|null)|(?<punctuation>[{}[\],])/g;

/**
 * One <span> per token, the text itself kept verbatim line by line, so copying the block still
 * yields valid JSON.
 */
function highlight(line: string): ReactNode[] {
  const nodes: ReactNode[] = [];
  let last = 0;
  let index = 0;

  for (const match of line.matchAll(TOKEN)) {
    if (match.index > last)
      nodes.push(line.slice(last, match.index));

    const { key, colon, string, literal, punctuation } = match.groups ?? {};

    if (key)
      nodes.push(<span key={index++} className={TOKEN_COLORS.key}>{key}</span>);
    if (colon)
      nodes.push(colon);
    if (string)
      nodes.push(<span key={index++} className={TOKEN_COLORS.string}>{string}</span>);
    if (literal)
      nodes.push(<span key={index++} className={TOKEN_COLORS.literal}>{literal}</span>);
    if (punctuation)
      nodes.push(punctuation);

    last = match.index + match[0].length;
  }

  if (last < line.length)
    nodes.push(line.slice(last));

  return nodes;
}

export function JsonCodeBlock({ code, className }: { code: string; className?: string }) {
  return (
    <pre className={cn('overflow-x-auto rounded-md border p-3 font-mono text-xs leading-relaxed', PANEL, className)}>
      <code>
        {code.split('\n').map((line, i) => (
          <span key={i} className="block whitespace-pre">
            {highlight(line)}
          </span>
        ))}
      </code>
    </pre>
  );
}
