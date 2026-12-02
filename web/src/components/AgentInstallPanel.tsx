import { useQuery } from '@tanstack/react-query';
import { BookOpen, RefreshCw, Sparkles } from 'lucide-react';
import { useTranslation } from '@/i18n';
import { AGENT_PROMPT_URL, fetchAgentPrompt } from '@/lib/agentPrompt';
import { qk } from '@/lib/query';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { CopyButton } from '@/components/CopyButton';
import { Skeleton } from '@/components/ui/skeleton';

/**
 * "Let an agent install this": the prompt the landing's install tab puts in front of a person, and
 * the one button that hands it to their agent.
 *
 * The text is shown beside the button that copies it, because a copy button that gives back
 * something other than what the person is reading is the failure this shape exists to avoid. The
 * prompt itself stays English in every locale - it is an instruction for a model, and translating it
 * would put a translation between the model and the software it is configuring.
 */
export default function AgentInstallPanel() {
  const { t } = useTranslation();
  const l = t.landing.install;

  // One static document per installation, so the answer cannot go stale under the reader.
  const prompt = useQuery({ queryKey: qk.agentPrompt, queryFn: fetchAgentPrompt, staleTime: Infinity });

  return (
    <div className="grid gap-4">
      <p className="max-w-2xl text-sm text-muted-foreground md:text-base">{l.agentLead}</p>

      <Card>
        <CardContent className="flex flex-col gap-3 p-5">
          <div className="flex flex-wrap items-center justify-between gap-2">
            <div className="flex items-center gap-2">
              <span className="flex size-8 items-center justify-center rounded-full bg-primary text-primary-foreground">
                <Sparkles className="h-4 w-4" aria-hidden="true" />
              </span>
              <h3 className="text-sm font-semibold md:text-base">{l.agentPromptTitle}</h3>
            </div>
            {prompt.data ? (
              <CopyButton
                value={prompt.data}
                label={l.agentPromptCopy}
                copiedTitle={l.agentPromptCopied}
                copyFailedTitle={l.agentPromptCopyFailed}
                className="h-11 px-5"
              />
            ) : null}
          </div>

          {prompt.isPending ? (
            <div role="status">
              <span className="sr-only">{l.agentPromptTitle}</span>
              <Skeleton className="h-64 rounded-md" />
            </div>
          ) : prompt.isError ? (
            <div className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground">
              <span>{l.agentPromptFailed}</span>
              {/* the document is the same text: reading it beats a retry that fails again */}
              <Button asChild size="sm" variant="outline">
                <a href={AGENT_PROMPT_URL} target="_blank" rel="noreferrer">
                  <BookOpen className="h-4 w-4" aria-hidden="true" />
                  {l.agentPromptOpen}
                </a>
              </Button>
              <Button size="sm" variant="ghost" onClick={() => void prompt.refetch()}>
                <RefreshCw className="h-4 w-4" aria-hidden="true" />
                {l.agentPromptRetry}
              </Button>
            </div>
          ) : (
            <pre className="max-h-72 overflow-y-auto whitespace-pre-wrap break-words rounded-md border bg-muted/40 p-3 font-mono text-xs leading-relaxed">
              {prompt.data}
            </pre>
          )}
        </CardContent>
      </Card>

      <Card>
        <CardContent className="grid gap-3">
          <p className="text-sm text-muted-foreground">{l.agentTokenNote}</p>
          <p className="text-sm text-muted-foreground">
            {l.agentReferenceNote}{' '}
            <a
              href="/agent-api.md"
              target="_blank"
              rel="noreferrer"
              className="font-mono text-xs font-medium text-primary underline-offset-4 hover:underline"
            >
              /agent-api.md
            </a>
          </p>
        </CardContent>
      </Card>
    </div>
  );
}
