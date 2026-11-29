import type { Ref, SelectHTMLAttributes } from 'react';
import styles from './TextField.module.css';
import { useFieldDescription } from './useFieldDescription';

export interface SelectFieldProps extends Omit<SelectHTMLAttributes<HTMLSelectElement>, 'id'> {
  label: string;
  hint?: string;
  error?: string;
  ref?: Ref<HTMLSelectElement>;
}

/** Labelled native `<select>` (same label, hint and error behaviour as `TextField`, SPEC 7.3). */
export function SelectField({
  label,
  hint,
  error,
  className,
  ref,
  children,
  'aria-describedby': extraDescribedBy,
  ...selectProps
}: SelectFieldProps) {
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
      <select
        {...selectProps}
        ref={ref}
        id={id}
        className={styles.input}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy}
      >
        {children}
      </select>
      {error && (
        <p id={errorId} role="alert" className={styles.error}>
          {error}
        </p>
      )}
    </div>
  );
}
