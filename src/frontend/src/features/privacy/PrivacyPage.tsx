import { Link } from 'react-router';
import { useMe } from '../auth/hooks';
import styles from './PrivacyPage.module.css';

/**
 * Privacy notice (SPEC 6.3, 7.8, ADR-014): static, public, precached for offline. If retention, region or
 * logging change, this text changes in the same PR.
 */
export function PrivacyPage() {
  const { data: user } = useMe();

  return (
    <article className={styles.page}>
      <h1>Privacy</h1>
      <p className={styles.lead}>
        This notice explains what MyTodoApp stores about you, why, where, for how long, and how to
        delete your account.
      </p>

      <section>
        <h2>What is stored</h2>
        <ul>
          <li>Your email address.</li>
          <li>A hash of your password. Your password itself is never stored.</li>
          <li>
            The lists and tasks you create: list names, task titles, notes, due dates, priorities,
            whether a task is done, and when things were created, changed or completed.
          </li>
          <li>
            A sign-in cookie, used only to keep you signed in. It is strictly necessary. There are
            no tracking or analytics cookies.
          </li>
        </ul>
      </section>

      <section>
        <h2>Why</h2>
        <p>
          Only to provide the app: your account and your tasks. Your data is not shared, sold, or
          used for advertising or analytics.
        </p>
      </section>

      <section>
        <h2>Where</h2>
        <p>In Microsoft Azure, in the EU region France Central.</p>
      </section>

      <section>
        <h2>How long</h2>
        <p>
          Until you delete your account. When you delete it, your data is removed from the live
          database immediately, and backups are deleted automatically within about 14 days.
        </p>
      </section>

      <section>
        <h2>Logs</h2>
        <p>
          Application logs contain technical data only (ids, errors and request metadata). They
          contain no email addresses and no task or list content. Logs are kept for 30 days.
        </p>
      </section>

      <section>
        <h2>How to delete your account</h2>
        <p>
          Go to the Account page, choose &ldquo;Delete my account&rdquo; and confirm with your
          password. Deletion is immediate and permanent.
        </p>
      </section>

      <section>
        <h2>Exporting your data</h2>
        <p>Data export is not available yet.</p>
      </section>

      <p className={styles.back}>
        {user ? (
          <Link to="/today" className={styles.link}>
            Back to Today
          </Link>
        ) : (
          <Link to="/login" className={styles.link}>
            Sign in
          </Link>
        )}
      </p>
    </article>
  );
}
