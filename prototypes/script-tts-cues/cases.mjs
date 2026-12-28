// PROTOTYPE, throwaway (#684). Lines are Project Gutenberg text (844, 3825, 805); * marks a direction we added or moved.
// voice = a character of the local pride-and-prejudice project whose reference audio is cloned.
export const TAKES = 2;
export const delivery = [
  ['languidly','Bingley','I don’t know that I am much interested in your family life, Lane.','Languidly','Speak languidly.'],
  ['gravely','Mr. Bennet','There were no cucumbers in the market this morning, sir. I went down twice.','Gravely','Speak gravely.'],
  ['sternly','Lady Catherine','Both, if necessary, I presume. What are your politics?','Sternly','Speak sternly.'],
  ['with feeble defiance','Elizabeth','I’ve a right to be here if I like, same as you.','with feeble defiance','Speak with feeble defiance.'],
  ['angrily','Elizabeth','You’re going to let yourself down to marry that low common woman!','angrily','Speak angrily.'],
  ['in a pathetic voice','Mr. Darcy','Miss Prism, more is restored to you than this hand-bag. I was the baby you placed in it.','In a pathetic voice','Speak in a pathetic voice.'],
];
// id, voice, line, printed cue, reworded cue, tag
export const sounds = [
  ['laugh','Bingley','Of course not! What could have put such an idea into your pretty little head?','Laughing','Laugh, then speak while still laughing.','(laugh)'],
  ['laugh (second line)','Mr. Bennet','He did. I think it must be regarded as her property, Mrs. Pearce.','laughing','Laugh, then speak while still laughing.','(laugh)'],
  ['sigh','Elizabeth','Yes, I suppose some day I’ll marry a ton of it—out of sheer boredom.','Sighs','Sigh, then speak wearily.','(sigh)'],
  ['sob','Jane','But I ain’t got sixty pounds.','weeping','Sob, then speak while crying.','(sob)'],
  ['cough','Mr. Darcy','There were no cucumbers in the market this morning, sir. I went down twice.','Coughing','Cough, then speak.','(cough)'], // *
  ['gasp','Mr. Darcy','What do you expect me to say to you?','With a gasp','Gasp, then speak breathlessly.','(gasp)'], // *
];
// id, voice, sound listened for (null: transcript only), {form: text}
export const middle = [
  ['sigh in the middle','Elizabeth','sigh',{
    none:'Good heavens, no—with whom would I begin the next dance? There’s no color in a dance since the French officers went back.',
    printed:'Good heavens, no—with whom would I begin the next dance? (Sighs.) There’s no color in a dance since the French officers went back.',
    tag:'Good heavens, no—with whom would I begin the next dance? (sigh) There’s no color in a dance since the French officers went back.'}],
  ['laugh in the middle','Bingley','laugh',{
    none:'Pickering could set you up in one: he’s lots of money. He’ll have to pay for all those togs.',
    printed:'Pickering could set you up in one: he’s lots of money. (Chuckling.) He’ll have to pay for all those togs.',
    tag:'Pickering could set you up in one: he’s lots of money. (laugh) He’ll have to pay for all those togs.'}],
  ['action in round brackets','Jane',null,{ printed:'Victoria. The Brighton line. (Sinks into a chair.) You must forgive me.' }], // *
  ['ordinary aside','Jane',null,{ printed:'My aunt (she was a good woman, mind you) died of influenza: so they said.' }], // *
];
export const otherModels = ['voxcpm2','chatterbox','qwen3-base'];
