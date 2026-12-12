import { useCallback, useMemo } from "react";
import { accountSignedIn } from "../../../hooks/useAccount";
import { useOwnerDocument } from "../../progress/hooks/useOwnerDocument";
import {
  documentKeyOf,
  normalizeTraining,
  type TrainingDocument,
} from "../core/progress";
import type { Syllabus } from "../core/syllabus";

/**
 * The owner's training document: loaded once the account answers, saved a
 * beat after each change. A visitor's browser asks only whether anyone is
 * signed in, and never for the document.
 */
export function useTraining(from: Syllabus) {
  const owner = useOwnerDocument<TrainingDocument>(
    documentKeyOf(from),
    800,
    accountSignedIn,
  );
  const { set } = owner;
  const document = useMemo(
    () => normalizeTraining(owner.value, from),
    [owner.value, from],
  );
  const change = useCallback(
    (fn: (current: TrainingDocument) => TrainingDocument) =>
      set((current: TrainingDocument | null) =>
        fn(normalizeTraining(current, from)),
      ),
    [set, from],
  );
  return {
    status: owner.status,
    saving: owner.saving,
    failed: owner.failed,
    document,
    change,
  };
}

export type Training = ReturnType<typeof useTraining>;
