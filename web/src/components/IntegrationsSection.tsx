import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Loader2, Trash2 } from 'lucide-react';
import { Badge } from '@/components/ui/badge';
import { CopyButton } from '@/components/CopyButton';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { Label } from '@/components/ui/label';
import { Switch } from '@/components/ui/switch';
import {
  AlertDialog, AlertDialogAction, AlertDialogCancel, AlertDialogContent, AlertDialogDescription,
  AlertDialogFooter, AlertDialogHeader, AlertDialogTitle,
} from '@/components/ui/alert-dialog';
import { useToast } from '@/hooks/use-toast';
import { useTranslation } from '@/i18n';
import { api } from '@/services/api';
import { formatDate } from '@/lib/datetime';
import { apiErrorText, qk } from '@/lib/query';
import type { AgentTokenDto, CreatedAgentTokenDto } from '@/types/contracts';

/**
 * Settings → Integrations: the credentials an AI agent or a script dials this installation with.
 *
 * Two things this page has to make true. The secret appears exactly once, because the installation
 * keeps a digest and cannot show it again - so the moment of creation is also the only moment a
 * person can copy it. And the page explains what the surface is, because a token is not a thing you
 * hand to something unless you know what it opens.
 */
export default function IntegrationsSection() {
  const { t, locale } = useTranslation();
  const { toast } = useToast();
  const queryClient = useQueryClient();
  const i = t.settings.integrations;

  const access = useQuery({ queryKey: qk.agentAccess, queryFn: () => api.getAgentAccess() });
  const accessDto = access.data;

  const [name, setName] = useState('');
  const [readOnly, setReadOnly] = useState(false);
  // The minted secret lives only in this state: once dismissed it is gone for good.
  const [issued, setIssued] = useState<CreatedAgentTokenDto | null>(null);
  const [revokeTarget, setRevokeTarget] = useState<AgentTokenDto | null>(null);

  const create = useMutation({
    mutationFn: () => api.createAgentToken({ name: name.trim() || undefined, readOnly }),
    onSuccess: async (created) => {
      setIssued(created);
      setName('');
      setReadOnly(false);
      await queryClient.invalidateQueries({ queryKey: qk.agentAccess });
    },
    onError: (e) => toast({ title: apiErrorText(e, t), variant: 'destructive' }),
  });

  const revoke = useMutation({
    mutationFn: (id: string) => api.revokeAgentToken(id),
    onSuccess: async () => {
      setRevokeTarget(null);
      await queryClient.invalidateQueries({ queryKey: qk.agentAccess });
    },
    onError: (e) => toast({ title: apiErrorText(e, t), variant: 'destructive' }),
  });

  const origin = typeof window === 'undefined' ? 'http://localhost:8080' : window.location.origin;
  const mcpConfig = [
    '{',
    '  "mcpServers": {',
    '    "stock-indicators": {',
    '      "type": "http",',
    `      "url": "${origin}/mcp",`,
    '      "headers": { "Authorization": "Bearer <token>" }',
    '    }',
    '  }',
    '}',
  ].join('\n');

  return (
    <div className="grid gap-6">
      <p className="max-w-2xl text-sm text-muted-foreground">{i.intro}</p>

      <Card>
        <CardContent className="grid gap-4">
          <div className="grid gap-1.5">
            <h3 className="text-sm font-semibold">{i.surfaceTitle}</h3>
            <p className="text-sm text-muted-foreground">{i.mcpNote}</p>
          </div>

          <pre className="overflow-x-auto rounded-md border bg-muted/40 p-3 font-mono text-xs leading-relaxed">{mcpConfig}</pre>

          <div className="flex flex-wrap items-center gap-3">
            <CopyButton value={mcpConfig} label={i.copy} copiedTitle={i.copied} copyFailedTitle={i.copyFailed} />
            <p className="text-sm text-muted-foreground">
              {i.referenceNote}{' '}
              <a
                href="/agent-api.md"
                target="_blank"
                rel="noreferrer"
                className="font-medium text-primary underline-offset-4 hover:underline"
              >
                /agent-api.md
              </a>
            </p>
          </div>
        </CardContent>
      </Card>

      {access.isPending ? (
        <div role="status" className="flex items-center gap-2 text-sm text-muted-foreground">
          <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" />
          {t.common.loading}
        </div>
      ) : access.isError ? (
        <div className="flex flex-wrap items-center gap-3 text-sm text-muted-foreground">
          <span>{apiErrorText(access.error, t)}</span>
          <Button size="sm" variant="outline" onClick={() => void access.refetch()}>{i.retry}</Button>
        </div>
      ) : !accessDto ? null : (
        <Card>
          <CardContent className="grid gap-4">
            <div className="grid gap-1.5">
              <h3 className="text-sm font-semibold">{i.tokensTitle}</h3>
              <p className="text-sm text-muted-foreground">{i.tokensNote}</p>
            </div>

            {accessDto.envTokenConfigured ? (
              <p className="rounded-md border border-dashed bg-muted/40 p-3 text-sm text-muted-foreground">
                {i.envTokenNote}
                {accessDto.envTokenReadOnly ? ` ${i.envTokenReadOnly}` : ''}
              </p>
            ) : null}

            {accessDto.tokens.length === 0 ? (
              <p className="text-sm text-muted-foreground">{i.noTokens}</p>
            ) : (
              <ul className="divide-y">
                {accessDto.tokens.map((token) => (
                  <li key={token.id} className="flex items-start gap-3 py-3">
                    <div className="min-w-0 flex-1">
                      <div className="flex flex-wrap items-center gap-2">
                        <span className="truncate font-medium">{token.name}</span>
                        {token.readOnly ? <Badge variant="secondary">{i.readOnlyBadge}</Badge> : null}
                      </div>
                      <div className="mt-1 flex flex-wrap items-center gap-x-3 gap-y-1 text-xs text-muted-foreground">
                        {/* the hint is all the digest ever yields: enough to recognise a token, not to use it */}
                        <code className="rounded bg-muted px-1.5 py-0.5 font-mono">{token.hint}</code>
                        <span>{i.created} {formatDate(token.created, locale)}</span>
                        <span>
                          {token.lastUsed
                            ? `${i.lastUsed} ${formatDate(token.lastUsed, locale)}`
                            : i.neverUsed}
                        </span>
                      </div>
                    </div>
                    <Button
                      type="button"
                      size="icon"
                      variant="ghost"
                      className="size-11 shrink-0 text-destructive"
                      aria-label={`${i.revoke}: ${token.name}`}
                      onClick={() => setRevokeTarget(token)}
                    >
                      <Trash2 className="h-4 w-4" aria-hidden="true" />
                    </Button>
                  </li>
                ))}
              </ul>
            )}

            {issued ? (
              <div className="grid gap-3 rounded-md border border-primary/50 bg-primary/[0.04] p-3">
                <div className="grid gap-1.5">
                  <h4 className="text-sm font-semibold">{issued.name}</h4>
                  <p className="text-sm text-muted-foreground">{i.secretNote}</p>
                </div>
                <div className="flex items-center gap-2">
                  <Input
                    readOnly
                    value={issued.secret}
                    aria-label={issued.name}
                    className="font-mono text-xs"
                    onFocus={(e) => e.currentTarget.select()}
                  />
                  <CopyButton
                    value={issued.secret}
                    label={i.copy}
                    copiedTitle={i.copied}
                    copyFailedTitle={i.copyFailed}
                    className="shrink-0"
                  />
                </div>
                <div>
                  <Button type="button" size="sm" variant="outline" onClick={() => setIssued(null)}>
                    {i.done}
                  </Button>
                </div>
              </div>
            ) : null}

            <div className="grid gap-3 border-t pt-4 sm:grid-cols-[1fr_auto] sm:items-end">
              <div className="grid gap-1.5">
                <Label htmlFor="agent-token-name">{i.nameLabel}</Label>
                <Input
                  id="agent-token-name"
                  value={name}
                  maxLength={80}
                  placeholder={i.namePlaceholder}
                  onChange={(e) => setName(e.target.value)}
                />
                <div className="mt-2 flex items-center gap-2">
                  <Switch
                    id="agent-token-readonly"
                    checked={readOnly}
                    onCheckedChange={(checked) => setReadOnly(checked === true)}
                  />
                  <Label htmlFor="agent-token-readonly">{i.readOnly}</Label>
                </div>
                <p className="text-xs text-muted-foreground">{i.readOnlyHint}</p>
              </div>
              <Button
                type="button"
                className="min-h-11"
                disabled={create.isPending}
                onClick={() => void create.mutate()}
              >
                {create.isPending ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" /> : null}
                {i.createToken}
              </Button>
            </div>
          </CardContent>
        </Card>
      )}

      <AlertDialog open={revokeTarget !== null} onOpenChange={(open) => { if (!open) setRevokeTarget(null); }}>
        <AlertDialogContent>
          <AlertDialogHeader>
            <AlertDialogTitle>
              {revokeTarget ? i.revokeTitle.replace('{{name}}', revokeTarget.name) : i.revokeTitle}
            </AlertDialogTitle>
            <AlertDialogDescription>{i.revokeNote}</AlertDialogDescription>
          </AlertDialogHeader>
          <AlertDialogFooter>
            <AlertDialogCancel disabled={revoke.isPending}>{t.common.cancel}</AlertDialogCancel>
            <AlertDialogAction
              className="bg-destructive text-destructive-foreground hover:bg-destructive/90"
              disabled={revoke.isPending}
              onClick={(e) => {
                e.preventDefault();
                if (revokeTarget) void revoke.mutate(revokeTarget.id);
              }}
            >
              {revoke.isPending ? <Loader2 className="h-4 w-4 animate-spin" aria-hidden="true" /> : null}
              {i.revoke}
            </AlertDialogAction>
          </AlertDialogFooter>
        </AlertDialogContent>
      </AlertDialog>
    </div>
  );
}
