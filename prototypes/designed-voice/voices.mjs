// PROTOTYPE, throwaway (#736). Everything here was written by hand, before hearing any clip.
// plain: today's kind (age, accent, timbre, pace), with facts from the book. rich: the same words plus temperament and inner conflict.
// Samples: neutral is the app's own sentence, for everyone. calm and emotional are ours, in the character's manner, about the same length.
import { FORMS, NEUTRAL } from '../cue-form/cues.mjs';
export const NEUTRAL_SAMPLE = 'The morning light filtered through oak trees as Sarah walked along the winding path. A soft breeze carried the scent of pine and rain, and a hawk cried out.';
export const CAST = {
  'Elizabeth Bennet': { book: 'pride', who: 'Twenty. Lively, playful and sharp-eyed, a gentleman’s daughter from the country. Proud of her own judgement.',
    plain: 'A young Englishwoman of twenty with an educated southern accent. A clear, bright voice of medium pitch, light and quick.',
    more: 'Playful, warm and amused by people’s follies; proud of her own judgement, and fierce for those she loves.',
    calm: 'I walked to the village this morning and met three people, all of whom told me it looked like rain. I thanked each of them as if it were news, and came home perfectly dry.',
    emotional: 'How dare you stand there and call it kindness! You broke her heart, and you slept soundly after it! I trusted you, I defended you to everyone, and I was never so ashamed!',
    lines: [['walk-21-0', NEUTRAL['walk-21-0']], ['proposal-14-0', FORMS['proposal-14-0'].voice], ['walk-17-0', 'Speak with embarrassed affection, quick and soft, the voice warm and a little unsteady.']] },
  'Mr. Darcy': { book: 'pride', who: 'Twenty-eight. Rich, proud and reserved, with strong feelings he hides.',
    plain: 'An English gentleman of twenty-eight with an upper-class accent. A deep, smooth baritone, low and resonant, slow and exact.',
    more: 'Proud, reserved and used to being obeyed; strong feeling runs under the stiff manner, and it costs him to show it.',
    calm: 'I have written to my steward about the lower road, and it will be mended before the winter. I do not care for company, but I would not have my tenants walk home in the mud.',
    emotional: 'Do you suppose I have not tried to forget you? I have tried every hour! I have been proud, and cold, and wretched, and I would give up all of it now to hear you say my name!',
    lines: [['ball-27-0', NEUTRAL['ball-27-0']], ['proposal-4-0', FORMS['proposal-4-0'].voice], ['walk-7-1', FORMS['walk-7-1'].voice]] },
  'Abigail': { book: 'heather', who: 'An old servant, tall and severe, who raised the twins and rules the house. Pious and grim, and loves them deeply without saying so.',
    plain: 'An old Englishwoman in her late sixties, a housekeeper with a plain country accent. A low, dry, slightly rough voice, firm and unhurried.',
    more: 'Stern, pious and used to ruling; deep love for the girls she raised, and fear for them, hides under it.',
    calm: 'The linen is aired and the silver is counted, and there is a fire lit in the back room. Wipe your shoes, if you please. I have kept this house for forty years, and I keep it clean.',
    emotional: 'You will not go out of that door while I have breath! I rocked you in these arms when you were a day old, and I will not stand by and see you lost! Oh, child, child, come back!',
    lines: [['jam', 'Speak quietly and gravely, in an ordinary, practical tone.'], ['forbid-54-2', FORMS['forbid-54-2'].voice], ['forbid-59-0', 'Speak with grief, low and choked, the voice thick with tears.']] },
  'Bluebell': { book: 'heather', who: 'Twenty-one. Happy-hearted, affectionate and quick to laugh, brought up in a lonely country house. She has a “soft clear voice”.',
    plain: 'A young Englishwoman of twenty-one with a gentle, educated accent. A soft, clear, fairly high voice, light and flowing.',
    more: 'Sunny, affectionate and quick to laugh, with a grave and tender side; sheltered all her life, she feels things deeply.',
    calm: 'The daffodils are out by the gate, and there is a robin who follows me all along the path. I have told him he may have the crumbs, if he will only leave my seeds where they are.',
    emotional: 'No, don’t tell me it will pass! He was here, he was laughing, and now the room is so quiet! I can’t bear it, I can’t! Oh, please, somebody tell me what I am to do!',
    lines: [['morning-20-0', NEUTRAL['morning-20-0']], ['cradle-108-2', FORMS['cradle-108-2'].voice], ['cradle-110-0', 'Speak with weeping despair, the voice breaking, sobbing on the last words.']] },
};
for (const [n, c] of Object.entries(CAST)) { c.rich = `${c.plain} ${c.more}`; if (c.rich.length > 250 || c.rich.length < 140) throw Error(`${n} rich ${c.rich.length}`);
  for (const s of ['calm', 'emotional']) if (c[s].length > 190 || c[s].length < 140) throw Error(`${n} ${s} ${c[s].length}`); }
// A calm Abigail line; the test set has none. Heather's Mistress: "speaking in her usually quiet, grave tone".
export const JAM = { text: 'Rachael is waiting to have the stores given out', sound: 'quiet and grave, ordinary housekeeping' };
