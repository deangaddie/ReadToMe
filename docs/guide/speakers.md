# Name the speakers

Discover the book's characters and give every line of speech a speaker. Narration belongs to the Narrator. Each quoted line needs the character who says it, because that character's voice will read it. In a script, Import has already done this for every line labelled with a name.

## How

1. Optionally, on the Cast page, choose **Discover** to have the LLM suggest the cast with their aliases. Untick anyone you don't want and choose the button that counts the rest, for example **Add 3 selected**. Attribution also creates characters as it meets them, so this step is optional; it helps most when the main characters have several names.
2. Choose **Attribute…** on the Speakers row, then what the LLM should work out:
   - **Speakers and delivery cues** gives a speaker, and a delivery cue, to each dialog line that has no speaker. In a script it also asks for the delivery cues the script did not give.
   - **Delivery cues only** never changes a speaker. It takes the lines that have a speaker but no cue yet, for example lines you assigned by hand. Where a line's cue changes, its audio is discarded.

   Each choice says how many lines it takes before you press **Start**. Progress shows on the Speakers row and in Activity. A paragraph it could not settle shows **Failed** or **Unknown**. The row also says how many lines have no delivery cue yet. You can confirm the step without them.
3. Review in **Speakers** mode on the Book page. Click a line's speaker chip to pick another character, clear it, or add a **New character…**. To fix many at once, tick paragraphs and use **Bulk assign speaker**, or **Attribute…** to run the LLM on just those again: with **Speakers and delivery cues** it replaces the speakers they have, and with **Delivery cues only** it asks again even for lines that have a cue. To run it on one volume, part or chapter, choose **Attribute…** in its menu. Attribution never overwrites a delivery cue you typed yourself, or a speaker that a script's label named. In a book with a script, each line shows its label as printed, such as `Q.`, before the text. Hover over a label to see whether attribution keeps the speaker or works it out. **Script labels** beside **Pronunciations** hides or shows them.
4. When quoted speech was read in as narration, use **Release narration** on the paragraph, chapter or part menu. It turns those paragraphs into dialog that needs a speaker.
5. Tidy the cast. When one person appears under two names, open the extra one and choose **Merge**, keeping its name as an alias. Add other names under **Aliases** so later attribution finds the right character. For a first-person book, set **Narrated by** on the Narrator row.

Changing the speaker of a line that already has audio discards that audio.

## Done when

No paragraphs are unassigned and you have read through the speakers. Then choose **Confirm review**. If new unassigned paragraphs appear later, the step asks for attention again.
