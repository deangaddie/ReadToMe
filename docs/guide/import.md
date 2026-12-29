# Import the book

Bring the book in from an epub, a text file or a Fountain screenplay so ReadToMe has something to read. Creating a project stores the file; reading it in splits it into volumes, parts, chapters and paragraphs, which every later step works on.

## How

1. On the Projects page, choose **New project**. Fill in **Book title**, **Project title** and **Author**, then drop the book on **Drop the book here** (epub, txt or fountain, up to 100 MB) and choose **Create**. The project title names the project folder and follows the book title until you change it. The book title is the one the finished audiobook carries.
2. On the Overview, choose **Read book** on the Import row. An epub is split by its own table of contents. Text the contents leave out is kept: it joins the chapter before it, or becomes a chapter of its own at the start of the book. A text file comes in as one chapter, which the Structure step can split, except a play, which is split by its acts. Plays, trial transcripts and other scripts are recognised by themselves (see below), and a **.fountain** file is always read as one. An epub that is far larger than a normal book is refused with a message naming the limit: 250 MB unzipped, 10,000 files, or 10,000,000 characters in one chapter file. To raise one, change the `EpubImport` setting the message names in `appsettings.Local.json` and restart ReadToMe.
3. While you are on the Overview, add a cover on the project card (**Add a cover**: JPG, PNG or WebP, up to 10 MB). The cover is embedded in the exported audiobook. The same card edits the title and author.
4. If the book is narrated entirely by one voice, with no dialog to cast, turn on **Narrator only**: only narration then gets audio.

**Reread… (auto splits)** reads the source file in again from scratch. It deletes everything made since: attribution, audio, edits, inserted titles and pauses, and your confirmed and skipped steps. Use it only to start over.

## Scripts

ReadToMe looks for script sections, in a play or inside an ordinary novel: lines that start with a speaker's name or with **Q.** and **A.**, by at least two speakers taking turns. A book without one is read in as usual.

- **Labels** such as **ALGERNON.** leave the spoken text, and the named character gets the line. Characters the cast doesn't have yet are created. A line labelled for several known people goes to the first one named, and a crowd (**ALL.**) becomes a character of its own.
- **Q.**, **A.**, **HE**, **SHE**, **THEY** and **IT** name nobody, so those lines have no speaker until you attribute them.
- **Directions** are what stands in square brackets, in round ones right after a label, and in all round ones where the script clearly uses them that way. One before the speech that is only about how it is said, such as **[Languidly.]** or **[With a sigh.]**, becomes the line's delivery cue and is not read aloud. A laugh, chuckle, sigh, sob, cough or gasp inside a speech, such as **[Coughs.]**, stays in the text, for the voice to perform. The narrator reads every other direction.
- **Paragraphs without a label** are read in as usual.
- **Acts** start chapters in a text file: a line such as **ACT I**, **ACT ONE** or **FIRST ACT** with at least 5 labelled speeches after it. The heading becomes the chapter title and leaves the text. Everything before the first act is one untitled chapter, and the narrator reads the scene headings. A script with numbered scenes (**SCENE II.**) and no acts is split by scene instead. An epub keeps its table of contents, and **Reread with split rules…** follows your rules, not the acts.

A text file needs a blank line between speeches, or no blank lines at all.

When a script was found, the Import row says so: in how many chapters, how many lines, how many speakers the script named and how many lines are left for attribution. **Show labels** lists each chapter's labels with their speakers and lines, and how many directions became delivery cues. A chapter's name opens it in Speakers mode. These counts are from the import and don't follow your edits.

If ReadToMe took an ordinary book for a script, choose **Reread as an ordinary book…** on the Import row or in the Book page's actions menu. The labels go back into the text and are read aloud, and the speakers they gave are lost. Like every reread, it deletes attribution, audio, edits and your confirmed and skipped steps. The cast stays, so characters made from the labels remain, without lines. The book remembers the choice: later rereads, **Reread with split rules…** included, don't look for scripts either. The Import row then says **read without looking for scripts**, and **Reread and look for scripts…** turns the search on again.

## Fountain screenplays

Fountain is a plain-text format for screenplays that marks what each line is, so ReadToMe doesn't have to guess. Only the file ending counts: a **.txt** file that holds Fountain is read like any other text file, so rename it to **.fountain** first.

- **Characters and their dialogue** become speeches, as in any script. **(O.S.)**, **(O.C.)**, **(V.O.)**, **(CONT'D)** and **(MORE)** are not read aloud. Other brackets after the name, and brackets on a line of their own, are directions, sorted as above. Brackets within a line of dialogue are spoken.
- **The narrator** reads the action, scene headings, centred text, and lyrics outside a speech. Quotes in the action stay with the narrator, because in a screenplay they are mostly signs and titles.
- **Not read:** the title page, notes, cut text, synopses, transitions such as **CUT TO:**, page breaks and scene numbers.
- **Chapters** come from the highest level of **#** sections in the file. Deeper sections are left out, and text before the first one is an untitled chapter. Without sections the file is one chapter. Scene headings don't start chapters.

**Reread with split rules…** still reads the file as Fountain. Your rules replace its sections, and are checked against section names, scene headings and action, never against speech. A matching line becomes the title and is not read aloud. To give each scene a chapter, use the prefix **INT.** or **EXT.**. There is no **Reread as an ordinary book…** for a Fountain file. For a plain reading, make a new project from a **.txt** copy.

If **INT.** or **EXT.** sounds wrong in the scene headings, add a Pronunciation, for example **INT** read as "interior".

## Done when

The Import row reads **Done** and shows how many items the book was read into.
