import { useEffect, useRef, useState, type ButtonHTMLAttributes } from 'react';
import { Check, Copy } from 'lucide-react';
import { useToast } from '@/hooks/use-toast';
import { copyText } from '@/lib/clipboard';
import { Button } from '@/components/ui/button';

interface CopyButtonProps extends Omit<ButtonHTMLAttributes<HTMLButtonElement>, 'onClick' | 'children'> {
  /** The exact text that goes to the clipboard. */
  value: string;
  label: string;
  /** Toast after a successful copy; the button itself only changes icon. */
  copiedTitle: string;
  /** Toast when neither the clipboard API nor the fallback worked. */
  copyFailedTitle: string;
}

/**
 * The one way this app puts text on the clipboard: the clipboard API, the textarea fallback for an
 * insecure origin, a toast when both fail, and the icon that says it worked.
 *
 * A copy button that fails silently is worse than no button at all, because the person believes the
 * text is already where they need it.
 */
export function CopyButton({ value, label, copiedTitle, copyFailedTitle, ...props }: CopyButtonProps) {
  const { toast } = useToast();
  const [copied, setCopied] = useState(false);
  const timer = useRef<number | undefined>(undefined);

  // The reset belongs to the mounted button: unmount mid-feedback and there is nothing left to clear.
  useEffect(() => () => window.clearTimeout(timer.current), []);

  const handleClick = async () => {
    if (await copyText(value)) {
      toast({ title: copiedTitle });
      setCopied(true);
      window.clearTimeout(timer.current);
      timer.current = window.setTimeout(() => setCopied(false), 2000);
    } else {
      toast({ title: copyFailedTitle, variant: 'destructive' });
    }
  };

  return (
    <Button type="button" variant="outline" size="sm" onClick={() => void handleClick()} {...props}>
      {copied ? <Check className="h-4 w-4" aria-hidden="true" /> : <Copy className="h-4 w-4" aria-hidden="true" />}
      {label}
    </Button>
  );
}
