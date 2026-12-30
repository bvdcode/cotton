import { Share as ShareIcon } from "@mui/icons-material";
import { IconButton, type Slide } from "yet-another-react-lightbox";

interface LightboxShareButtonProps {
  slide: Slide;
  onShare: (event: { slide: Slide }) => void;
}

export const LightboxShareButton = ({
  slide,
  onShare,
}: LightboxShareButtonProps) => (
  <IconButton
    label="Share"
    icon={ShareIcon}
    renderIcon={() => <ShareIcon />}
    onClick={() => onShare({ slide })}
  />
);
