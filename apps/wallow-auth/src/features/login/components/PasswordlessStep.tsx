import { Button } from "@bc-solutions-coder/ui";
import { useEffect, useRef, type ReactNode } from "react";

/** Move focus only on a step change, leaving tab keyboard navigation alone on mount. */
export function PasswordlessStep(props: {
  sent: boolean;
  pending?: boolean;
  restartLabel: string;
  onRestart: () => void;
  children: ReactNode;
}) {
  const region = useRef<HTMLDivElement>(null);
  const previous = useRef(props.sent);
  useEffect(() => {
    if (previous.current !== props.sent) {
      previous.current = props.sent;
      region.current
        ?.querySelector<HTMLElement>('input:not([type="hidden"]), [role="status"]')
        ?.focus();
    }
  }, [props.sent]);

  return (
    <div ref={region} className="space-y-3">
      {props.children}
      {props.sent ? (
        <Button type="button" variant="link" disabled={props.pending} onClick={props.onRestart}>
          {props.restartLabel}
        </Button>
      ) : null}
    </div>
  );
}
