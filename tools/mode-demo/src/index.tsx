import React from 'react';
import {Composition, registerRoot} from 'remotion';
import {ModeDemo} from './mode-demo';

function Root() {
  return (
    <>
      <Composition
        id="embedded"
        component={ModeDemo}
        defaultProps={{mode: 'embedded'}}
        width={960}
        height={600}
        fps={60}
        durationInFrames={300}
      />
      <Composition
        id="floating"
        component={ModeDemo}
        defaultProps={{mode: 'floating'}}
        width={960}
        height={600}
        fps={60}
        durationInFrames={360}
      />
    </>
  );
}

registerRoot(Root);
