import type { Ref, TextareaHTMLAttributes } from 'react';
import styles from './TextField.module.css';
import { useFieldDescription } from './useFieldDescription';

export interface TextAreaFieldProps extends Omit<
  TextareaHTMLAttributes<HTMLTextAreaElement>,
  'id'
> {
  label: string;
  hint?: string;
  error?: string;
  ref?: Ref<HTMLTextAreaElement>;
}

/** Multi-line `TextField` (same label, hint and error behaviour, SPEC 7.3). */
export function TextAreaField({
  label,
  hint,
  error,
  className,
  ref,
  'aria-describedby': extraDescribedBy,
  ...textareaProps
}: TextAreaFieldProps) {
  const { id, hintId, errorId, describedBy } = useFieldDescription(hint, error, extraDescribedBy);

  return (
    <div className={[styles.field, className].filter(Boolean).join(' ')}>
      <label htmlFor={id} className={styles.label}>
        {label}
      </label>
      {hint && (
        <p id={hintId} className={styles.hint}>
          {hint}
        </p>
      )}
      <textarea
        {...textareaProps}
        ref={ref}
        id={id}
        className={`${styles.input} ${styles.textarea}`}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy}
      />
      {error && (
        <p id={errorId} role="alert" className={styles.error}>
          {error}
        </p>
      )}
    </div>
  );
}
