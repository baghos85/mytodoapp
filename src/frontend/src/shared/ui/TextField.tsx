import { useId, type InputHTMLAttributes, type Ref } from 'react';
import styles from './TextField.module.css';

export interface TextFieldProps extends Omit<InputHTMLAttributes<HTMLInputElement>, 'id'> {
  label: string;
  /** Helper text below the label (e.g. password rules), linked with `aria-describedby`. */
  hint?: string;
  /** Validation message: marks the input invalid, is linked with `aria-describedby` and announced. */
  error?: string;
  ref?: Ref<HTMLInputElement>;
}

/**
 * Labelled input with optional helper text and error (SPEC 7.3): the label is always visible, hint and
 * error are linked with `aria-describedby`, and the error is announced as it appears (`role="alert"`).
 */
export function TextField({ label, hint, error, className, ref, ...inputProps }: TextFieldProps) {
  const id = useId();
  const hintId = `${id}-hint`;
  const errorId = `${id}-error`;
  const describedBy = [hint ? hintId : null, error ? errorId : null].filter(Boolean).join(' ');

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
      <input
        {...inputProps}
        ref={ref}
        id={id}
        className={styles.input}
        aria-invalid={error ? true : undefined}
        aria-describedby={describedBy || undefined}
      />
      {error && (
        <p id={errorId} role="alert" className={styles.error}>
          {error}
        </p>
      )}
    </div>
  );
}
