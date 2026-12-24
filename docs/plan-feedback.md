# Plan - feedback from the app, through the site

An easy way to report a problem, suggest something or ask, from inside the app and without an account.
The app opens a page of 3dfastcraft.com with a form on it; what is sent arrives as an email.

The page and the two programs are live since 23 December 2026. The app's side is built, and goes out with the
next release.

## What is there now

- **The site is static.** nginx serves files; no program runs behind it and nothing on it can be written
  to. The form is the first thing that takes anything in, so that is where the care goes.
- **The server is shared** with other sites. A fault here must not reach them.
- **It already sends signed email**: the daily report. Feedback can go out the same way, with no mail
  service and no new key.
- **The pages' own policy fits.** Forms may only post to the site itself and only the site's own scripts
  run. Neither has to be loosened.
- **Feedback today** is a link in the site's footer and in the app's Classic menu, both to GitHub
  Discussions, which needs an account.

## What people see

**In the app**, in every mode: a Feedback button, and a small dialog behind it.

1. GitHub first: Issues for problems, Discussions for ideas and questions. The page offers the same.
2. Or, without an account: Report a problem, Suggest an idea, or Ask a question.
3. For a problem, a tick for the details of the last crash, when there was one. They are shown in full,
   with the user's folder taken out of any path, and are copied for pasting on the page.
4. Open the page opens it in the browser. **The app itself sends nothing.**

After a crash the next start offers the same dialog, once per crash.

**On the page**, `/feedback/`:

| Field | |
|---|---|
| What is it about | problem, idea or question; chosen already when coming from the app |
| What happened | the only one that must be filled in; up to 5,000 characters |
| Crash details | for a problem; up to 20,000 characters |
| Version, Windows, mode | filled in by the app, and can be changed or emptied |
| Email | optional, "only if you want an answer" |

Then a page that says it arrived, with a short number to refer to. It works without JavaScript. Below the
form stays the link to GitHub Discussions, for those who would rather talk in public.

Only the kind, version, Windows and mode are ever in the address, because addresses end up in logs. The
text and the email never are.

## How it works

```
browser --HTTPS--> nginx --local socket--> receiver --file--> waiting folder --> mailer --> your inbox
```

Two small programs instead of one, so that **what faces the internet can do almost nothing**:

- **The receiver** takes one form, checks it and writes one file. It has no network of its own, no keys, no
  mail and no view of the rest of the server. Broken into, it could write files in one folder.
- **The mailer** is started by the system the moment a message is written, is reachable by nobody, and has the
  signing key. It emails the message and keeps a copy. What the mail server puts off is tried again every five
  minutes.

Both in Python with its standard library alone, as the reports are: nothing to install or keep updated.
Both live in the site's folder in a `feedback/` of their own, with an `install.sh` like the reports'.

## Keeping it safe

| Against | What is done |
|---|---|
| Reading it on the way | HTTPS only, as the whole site is |
| Code in a message | It is only ever plain text: never shown on a web page, never put in a command, a file name or a database. The email is escaped, as the report's is |
| Extra recipients slipped into an email | The recipient and the subject are fixed. The sender's address is checked, has no line breaks, and is used for Reply-To alone |
| Floods | nginx allows a few a minute from one address, and a size of 200 KB. The receiver takes a set number an hour in all, then says to try later |
| A full disk | The waiting folder has a limit; past it the form says so and names GitHub |
| A flooded inbox | At most 100 emails a day; the rest wait, and one email says how many |
| Spam robots | A field people cannot see. A robot fills it in, gets the ordinary thank-you page, and learns nothing. Its message is kept apart and not emailed. So is one with more than three links, and the daily report shows how it begins, for it may be a person's |
| Harm to the other sites | The receiver has small limits on memory and processor, set by the system, and its own account. nginx refuses a bad configuration and puts the old one back, as deploying already does |

**No CAPTCHA.** Google's and the like would put another company's code on a site that promises none, and turn
away some of the people it is for. If spam gets through, the next step is one of our own.

**What is kept**: every message, for a year, in a folder the web server itself cannot read; robots' in another,
the latest 5,000. With each go the sender's address, the country it is in, and the browser, its platform and languages. What a flood is turned away with is not kept.

## What the privacy page has to say

It needs a section on the form: what is sent, that the email is optional, where it goes, how long it is kept
and how to have it deleted. It goes up on the day the form does.

**Something to put right whether or not this is built.** The page says the app "never connects to anything"
and has "no network code of any kind". That is out of date: over MCP it downloads a model from an address it
is given, and Web link serves the scene to a browser. Both happen only when asked for, and the page should
say so. It also says the site "runs no scripts", and there is one: the keys of the picture viewer.

## Not in the first version

- **Screenshots and models.** A picture is useful, but a file from a stranger is the riskiest thing a form can
  take, and a phone's photo can carry where it was taken. Second version: PNG and JPEG only, up to 5 MB,
  checked by content and not by name, hidden data removed, never served from the site. Until then the
  thank-you page can say that a picture may be sent in answer to the reply.
- **A public list of requests**, with votes. GitHub Discussions does that.
- **Sending from inside the app**, without the browser. It would make the app one that sends things.

## Steps

1. **Receiver and mailer**, with tests run here: a proper message, one too long, broken forms, line breaks in
   the email, a robot's, a flood, a full folder, the mail server not answering.
2. **The page, the thank-you and error pages, and the privacy text.**
3. **On the server**, when you say so: installed, one real message from you, then a flood from here to see it
   held back and the other sites unaffected.
4. **The app**: the button, the dialog and the offer after a crash. Released only once the page is live, or the
   button leads nowhere.
5. **Later**: screenshots.

The daily report gains a line: how many came, and whether any are stuck. A form that fails quietly is worse
than none.

## To decide

1. **Which address it goes to.** The report's is simplest. Your answers would come from it, so people who write
   would see it: one made for the project keeps your own private.
2. **Screenshots** in the first version, or later as above.
3. **How long** messages are kept: a year is proposed.
