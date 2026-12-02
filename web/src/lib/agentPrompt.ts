/**
 * The install-and-configure prompt the landing copies for an agent.
 *
 * The prompt is a markdown document, because a person may want to open it and read it; the copy
 * target is the fenced block inside it, which is the part meant for an agent. A document without a
 * fence is returned as it is rather than dropped: an agent handed the whole page is still better off
 * than a person handed nothing.
 */
export const AGENT_PROMPT_URL = '/agent-prompt.md';

export function extractAgentPrompt(markdown: string): string {
  const lines = markdown.split(/\r?\n/);
  const start = lines.findIndex((line) => line.trim().startsWith('```'));
  if (start === -1) return markdown.trim();
  const end = lines.findIndex((line, i) => i > start && line.trim() === '```');
  if (end === -1) return markdown.trim();
  return lines.slice(start + 1, end).join('\n').trim();
}

/** Reads the prompt off the running installation, fence and all. */
export async function fetchAgentPrompt(): Promise<string> {
  const response = await fetch(AGENT_PROMPT_URL, { cache: 'no-cache' });
  if (!response.ok) throw new Error(`${response.status}`);
  return extractAgentPrompt(await response.text());
}
