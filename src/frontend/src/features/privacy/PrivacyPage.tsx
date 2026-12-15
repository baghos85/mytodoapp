import { Link } from 'react-router';
import { useMe } from '../auth/hooks';
import styles from './PrivacyPage.module.css';

/**
 * Privacy notice (SPEC 6.3, 7.8, 11.15, ADR-014, ADR-032, ADR-037): static, public, precached for offline. If
 * retention, region, logging or the AI provider change, this text changes in the same PR.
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
            The lists and tasks you create: list names, task titles, notes, due dates, due times and
            durations, priorities, whether a task is done, and when things were created, changed or
            completed.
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
          Only to provide the app: your account and your tasks. Your data is not sold or used for
          advertising or analytics. It is shared only with the AI provider, and only if you use the
          assistant.
        </p>
      </section>

      <section>
        <h2>Where</h2>
        <p>
          In Microsoft Azure, in the EU region France Central. If you use the AI assistant, what it
          sends may be processed outside the EU (see below).
        </p>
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

      {/* SPEC 11.15: only verified text is published; no bracketed placeholder. */}
      <section>
        <h2>AI assistant (only if you use it)</h2>
        <p>
          Your messages, your recent chat, and the lists and tasks the assistant looks up (names,
          titles, due dates, priorities and whether they are done; not the notes of your tasks), and
          today&rsquo;s date, are sent to the AI model Claude. Anthropic operates it on Microsoft
          Azure infrastructure. <strong>The processing may take place outside the EU.</strong> Your
          email address and password are never sent.
        </p>
        <p>
          Anthropic may keep content that its safety systems flag, for review; it is stored on
          Azure. Operational data without your text (such as usage figures) is stored by Anthropic
          outside Azure. Anthropic does not use your messages to train its models. Under its general
          terms, Anthropic deletes them within 30 days; content its safety systems flag may be kept
          for up to 2 years.
        </p>
        <p>
          We store your last 50 messages and your monthly usage in Azure, France Central. You can
          clear the chat at any time; deleting your account deletes the chat and your usage from our
          database (backups: within about 14 days).{' '}
          <strong>This does not delete copies the AI provider may still keep.</strong>
        </p>
        <p>Don&rsquo;t type anything you don&rsquo;t want to send to an AI provider.</p>
      </section>

      {/* SPEC 6.3, 7.8, ADR-037: the link sends the task's time too once tasks have times (SPEC 12.7). */}
      <section>
        <h2>Add to Google Calendar</h2>
        <p>
          <strong>Add to Google Calendar</strong> sends that task&rsquo;s title and date to Google
          when you press it; the event in Google is a copy that we don&rsquo;t change or delete,
          under Google&rsquo;s terms. Nothing is sent to Google unless you press it.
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
